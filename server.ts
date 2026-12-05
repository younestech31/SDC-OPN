import express, { type Request, type Response, type NextFunction } from 'express';
import { createServer as createViteServer } from 'vite';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import dotenv from 'dotenv';
import { dbManager } from './server/database.js';
import {
  addStatementLine,
  assignPartyFileRole,
  createOfficeFile,
  createParty,
  createTreasuryStatement,
  getWorkspaceSnapshot,
  matchStatementLine,
  postLedgerEntry,
  registerCashMovement,
  registerLedgerEntry,
  registerLegacyOfficeParty,
  settleCashMovement,
  updateOfficeFileStatus,
} from './server/services/coreService.js';
import {
  createAllocationHold,
  recordIncomingLoanChequeEvent,
  recordSdcClientAllocationOrPayment,
  registerIncomingLoanCheque,
  releaseAllocationHold,
  reverseSdcClientEntry,
} from './server/services/sdcAndLoansService.js';
import {
  approvePromoterBatch,
  cancelPromoterDraftBatch,
  createPromoterDraftBatch,
  extractPromoterEligibility,
  getPromoterReportSnapshot,
  issuePromoterCheque,
  prepareDepositSettlement,
  recordDepositSettlementChequeEvent,
  recordOfficeDeposit,
  recordPromoterChequeEvent,
  reviewPromoterBatchLine,
  verifyDepositTax,
} from './server/services/depositsAndPromoterService.js';
import { seedSyntheticUatData } from './server/services/seedService.js';

dotenv.config();

const __dirname = path.dirname(fileURLToPath(import.meta.url));

function extractBearerToken(req: Request): string | undefined {
  const header = req.headers.authorization;
  if (!header || !header.startsWith('Bearer ')) return undefined;
  return header.slice(7).trim();
}

function requireUnlockedAuth(req: Request, res: Response, next: NextFunction): void {
  const token = extractBearerToken(req);
  if (!dbManager.verifySessionToken(token)) {
    res.status(401).json({ error: 'الجلسة غير مصرح لها أو قاعدة البيانات مقفلة. أدخل عبارة المرور.' });
    return;
  }
  next();
}

function sendError(res: Response, err: unknown, status = 400): void {
  const message = err instanceof Error ? err.message : 'حدث خطأ غير متوقع في الخادم المحلي.';
  res.status(status).json({ error: message });
}

async function startServer() {
  const app = express();
  app.use(express.json({ limit: '25mb' }));

  // ---------- Auth & Encrypted Local DB Lifecycle ----------

  app.get('/api/auth/status', (_req, res) => {
    res.json({
      databaseExists: dbManager.databaseExists(),
      isUnlocked: dbManager.isUnlocked(),
    });
  });

  app.post('/api/auth/init', async (req, res) => {
    try {
      const { passphrase } = req.body ?? {};
      const result = await dbManager.initializeOrUnlock(passphrase, true);
      const snapshot = await dbManager.withRead((db) => getWorkspaceSnapshot(db));
      res.json({ token: result.token, snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/auth/unlock', async (req, res) => {
    try {
      const { passphrase } = req.body ?? {};
      const result = await dbManager.initializeOrUnlock(passphrase, false);
      const snapshot = await dbManager.withRead((db) => getWorkspaceSnapshot(db));
      res.json({ token: result.token, snapshot });
    } catch (err) {
      sendError(res, err, 401);
    }
  });

  app.post('/api/auth/lock', requireUnlockedAuth, async (_req, res) => {
    await dbManager.lock();
    res.json({ locked: true });
  });

  // ---------- Encrypted Backup & Restore ----------

  app.post('/api/backup/export', requireUnlockedAuth, async (_req, res) => {
    try {
      const backupInfo = await dbManager.createEncryptedBackup();
      res.json(backupInfo);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/backup/restore', async (req, res) => {
    try {
      // Allow restoring either when unlocked with valid Bearer token OR from startup screen with no active session
      if (dbManager.isUnlocked()) {
        const token = extractBearerToken(req);
        if (!dbManager.verifySessionToken(token)) {
          res.status(401).json({ error: 'الجلسة غير مصرح لها للاستعادة.' });
          return;
        }
      }
      const { passphrase, fileBase64 } = req.body ?? {};
      if (typeof fileBase64 !== 'string' || !fileBase64.trim()) {
        res.status(400).json({ error: 'بيانات ملف النسخة الاحتياطية مطلوبة.' });
        return;
      }
      const bytes = Buffer.from(fileBase64, 'base64');
      const result = await dbManager.restoreEncryptedBackup(bytes, passphrase);
      const snapshot = await dbManager.withRead((db) => getWorkspaceSnapshot(db));
      res.json({ token: result.token, restoreInfo: result.restoreInfo, snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // ---------- Protected Workspace & Financial Routes ----------

  app.get('/api/workspace', requireUnlockedAuth, async (_req, res) => {
    try {
      const snapshot = await dbManager.withRead((db) => getWorkspaceSnapshot(db));
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/workspace/seed-synthetic', requireUnlockedAuth, async (_req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        seedSyntheticUatData(db);
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Ledger (OPN & SDC)
  app.post('/api/ledger/entries', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = registerLedgerEntry(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/ledger/entries/:id/post', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        postLedgerEntry(db, { entryId: req.params.id, evidenceReference: req.body?.evidenceReference });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Reconciliation
  app.post('/api/reconciliation/statements', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = createTreasuryStatement(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/reconciliation/statements/:id/lines', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = addStatementLine(db, { ...req.body, statementId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/reconciliation/lines/:id/match', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        matchStatementLine(db, { statementLineId: req.params.id, ledgerEntryId: req.body?.ledgerEntryId });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Parties & File Roles
  app.post('/api/parties', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = createParty(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/party-file-roles', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = assignPartyFileRole(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // SDC Client Subledger & Holds
  app.post('/api/subledger/entries', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = recordSdcClientAllocationOrPayment(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/subledger/entries/:id/reverse', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = reverseSdcClientEntry(db, { ...req.body, originalEntryId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/subledger/holds', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = createAllocationHold(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/subledger/holds/:id/release', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = releaseAllocationHold(db, { ...req.body, holdId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Incoming Bank Loan Cheques
  app.post('/api/loan-cheques', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = registerIncomingLoanCheque(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/loan-cheques/:id/events', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = recordIncomingLoanChequeEvent(db, { ...req.body, chequeId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Office Deposits, Tax Verification & Settlements
  app.post('/api/deposits', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = recordOfficeDeposit(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/deposits/:id/verify-tax', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = verifyDepositTax(db, { ...req.body, depositId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/deposits/:id/prepare-settlement', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = prepareDepositSettlement(db, { depositId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/settlement-cheques/:id/events', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = recordDepositSettlementChequeEvent(db, { ...req.body, chequeId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Promoter Payment Eligibility, Batches, Cheques & Printable Report
  app.post('/api/promoter/eligibility', requireUnlockedAuth, async (req, res) => {
    try {
      const eligibility = await dbManager.withRead((db) => extractPromoterEligibility(db, req.body));
      res.json({ eligibility });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/batches', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = createPromoterDraftBatch(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/batches/:id/review-line', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        reviewPromoterBatchLine(db, { ...req.body, batchId: req.params.id });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/batches/:id/approve', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        approvePromoterBatch(db, { batchId: req.params.id });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/batches/:id/cancel', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        cancelPromoterDraftBatch(db, { batchId: req.params.id });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/batches/:id/issue-cheque', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = issuePromoterCheque(db, { ...req.body, batchId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/promoter/cheques/:id/events', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = recordPromoterChequeEvent(db, { ...req.body, chequeId: req.params.id });
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.get('/api/promoter/batches/:id/report', requireUnlockedAuth, async (req, res) => {
    try {
      const report = await dbManager.withRead((db) => getPromoterReportSnapshot(db, req.params.id));
      res.json({ report });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  // Files & Legacy Cash Movements & Legacy Parties
  app.post('/api/files', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = createOfficeFile(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/files/:id/status', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        updateOfficeFileStatus(db, { fileId: req.params.id, status: req.body?.status });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/movements', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = registerCashMovement(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/movements/:id/settle', requireUnlockedAuth, async (req, res) => {
    try {
      const snapshot = await dbManager.withTransaction((db) => {
        settleCashMovement(db, { movementId: req.params.id, status: req.body?.status, note: req.body?.note });
        return getWorkspaceSnapshot(db);
      });
      res.json({ snapshot });
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  app.post('/api/legacy-parties', requireUnlockedAuth, async (req, res) => {
    try {
      const data = await dbManager.withTransaction((db) => {
        const id = registerLegacyOfficeParty(db, req.body);
        return { id, snapshot: getWorkspaceSnapshot(db) };
      });
      res.json(data);
    } catch (err) {
      sendError(res, err, 400);
    }
  });

  if (process.env.NODE_ENV !== 'production') {
    const vite = await createViteServer({
      server: { middlewareMode: true, hmr: false },
      appType: 'spa',
    });
    app.use(vite.middlewares);
  } else {
    app.use(express.static(path.join(__dirname, 'dist')));
    app.get('*', (_, res) => {
      res.sendFile(path.join(__dirname, 'dist', 'index.html'));
    });
  }

  const PORT = Number(process.env.PORT) || 3000;
  app.listen(PORT, '0.0.0.0', () => {
    console.log(`ComptaOPN local server running on port ${PORT}`);
  });
}

startServer();
