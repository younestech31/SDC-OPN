import crypto from 'node:crypto';
import type { DatabaseSync } from 'node:sqlite';
import { OPN_ACCOUNT_ID, SDC_ACCOUNT_ID } from '../schema.js';

export function seedSyntheticUatData(db: DatabaseSync): void {
  const existingFiles = (db.prepare(`SELECT COUNT(*) AS cnt FROM office_files`).get() as { cnt: number }).cnt;
  if (existingFiles > 0) {
    throw new Error('تحتوي قاعدة البيانات بالفعل على سجلات؛ يمكن تحميل البيانات الاختبارية في قاعدة فارغة فقط.');
  }

  const now = Date.now();
  const d1 = '2026-12-01';
  const d2 = '2026-12-03';
  const d3 = '2026-12-05';

  // Files
  const file1 = crypto.randomUUID();
  const file2 = crypto.randomUUID();
  db.prepare(`INSERT INTO office_files (id, reference, title, opened_on, status, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, 'Open', ?)`).run(
    file1, 'NOT-2026-001', 'بيع سكن ترقوي — إقامة الياسمين (الوحدة A-04)', d1, now
  );
  db.prepare(`INSERT INTO office_files (id, reference, title, opened_on, status, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, 'Open', ?)`).run(
    file2, 'NOT-2026-002', 'عقد بيع مع وديعة جبائية — عمارة النخيل', d2, now + 1
  );

  // Parties
  const promoterId = crypto.randomUUID();
  const client1Id = crypto.randomUUID();
  const client2Id = crypto.randomUUID();
  const bankId = crypto.randomUUID();
  const taxOfficeId = crypto.randomUUID();

  db.prepare(`INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, 'Organization', ?, ?)`).run(
    promoterId, 'شركة العمران للترقية العقارية', 'مرقٍ عقاري معتمد', now
  );
  db.prepare(`INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, 'Individual', ?, ?)`).run(
    client1Id, 'محمد أمين بن علي', 'مشتري وحدة A-04', now + 1
  );
  db.prepare(`INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, 'Individual', ?, ?)`).run(
    client2Id, 'سليمان خالد', 'بائع / مودع', now + 2
  );
  db.prepare(`INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, 'Organization', ?, ?)`).run(
    bankId, 'البنك الوطني الجزائري (BNA)', 'بنك مموّل للقروض العقارية', now + 3
  );
  db.prepare(`INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, 'Organization', ?, ?)`).run(
    taxOfficeId, 'قباضة الضرائب — وهران المركزية', 'مصلحة التحصيل الضريبي', now + 4
  );

  // OPN Ledger entries (Fee receipt + Office disbursement + pending receipt)
  const opnRec1 = crypto.randomUUID();
  const opnDisb1 = crypto.randomUUID();
  db.prepare(
    `INSERT INTO ledger_entries VALUES (?, ?, 'Receipt', 1800000, ?, ?, 'Posted', 'OPN-REC-001', 'BORD-OPN-01', 'أتعاب عقد بيع NOT-2026-001', ?)`
  ).run(opnRec1, OPN_ACCOUNT_ID, d1, now, now);
  db.prepare(
    `INSERT INTO ledger_entries VALUES (?, ?, 'Disbursement', 450000, ?, ?, 'Posted', 'OPN-EXP-001', 'FAC-OPN-09', 'مصاريف تسيير وطوابع جبائية', ?)`
  ).run(opnDisb1, OPN_ACCOUNT_ID, d2, now + 10, now + 10);

  // SDC Ledger entries:
  // 1. Direct client contribution (Posted Receipt 150,000.00 DZD)
  const sdcDirectRec = crypto.randomUUID();
  // 2. Collected Bank Loan Cheque Receipt (Posted Receipt 600,000.00 DZD)
  const sdcLoanRec = crypto.randomUUID();
  // 3. Deposit Source Receipt (Posted Receipt 250,000.00 DZD)
  const sdcDepositRec = crypto.randomUUID();

  db.prepare(
    `INSERT INTO ledger_entries VALUES (?, ?, 'Receipt', 15000000, ?, ?, 'Posted', 'SDC-REC-101', 'VIR-CLT-101', 'تسبيق شخصي من المشتري محمد أمين', ?)`
  ).run(sdcDirectRec, SDC_ACCOUNT_ID, d1, now + 20, now + 20);
  db.prepare(
    `INSERT INTO ledger_entries VALUES (?, ?, 'Receipt', 60000000, ?, ?, 'Posted', 'SDC-LOAN-201', 'ENC-BNA-8841', 'تحصيل شيك قرض بنكي BNA رقم 884120', ?)`
  ).run(sdcLoanRec, SDC_ACCOUNT_ID, d2, now + 30, now + 30);
  db.prepare(
    `INSERT INTO ledger_entries VALUES (?, ?, 'Receipt', 25000000, ?, ?, 'Posted', 'SDC-DEP-301', 'VIR-DEP-301', 'وديعة ثمن العقار الخاضعة للتحقق الجبائي', ?)`
  ).run(sdcDepositRec, SDC_ACCOUNT_ID, d2, now + 40, now + 40);

  // Bank Statement + lines on SDC
  const stmtId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO treasury_statements VALUES (?, ?, 'REL-SDC-2026-12', ?, ?, 0, 100000000, ?)`
  ).run(stmtId, SDC_ACCOUNT_ID, d1, d3, now + 50);
  db.prepare(
    `INSERT INTO treasury_statement_lines VALUES (?, ?, ?, 'Receipt', 15000000, ?, 'VIR-CLT-101', 'تحويل المشتري', ?)`
  ).run(crypto.randomUUID(), stmtId, SDC_ACCOUNT_ID, d1, sdcDirectRec);
  db.prepare(
    `INSERT INTO treasury_statement_lines VALUES (?, ?, ?, 'Receipt', 60000000, ?, 'ENC-BNA-8841', 'تحصيل شيك قرض BNA', ?)`
  ).run(crypto.randomUUID(), stmtId, SDC_ACCOUNT_ID, d2, sdcLoanRec);
  db.prepare(
    `INSERT INTO treasury_statement_lines VALUES (?, ?, ?, 'Receipt', 25000000, ?, 'VIR-DEP-301', 'إيداع وديعة ضريبية', NULL)`
  ).run(crypto.randomUUID(), stmtId, SDC_ACCOUNT_ID, d2);

  // Incoming Loan Cheque #1 (Collected -> linked to sdcLoanRec)
  const loanCheque1 = crypto.randomUUID();
  db.prepare(
    `INSERT INTO incoming_loan_cheques VALUES (?, ?, '884120', ?, 70000000, 60000000, 60000000, ?, ?, ?, 'LN-BNA-2026-44', 'إقامة الياسمين', 'A-04', ?)`
  ).run(loanCheque1, bankId, d1, client1Id, file1, promoterId, now + 60);
  db.prepare(
    `INSERT INTO incoming_loan_cheque_events VALUES (?, ?, 1, 'Received', ?, ?, 'LN-BNA-2026-44', 'استلام الشيك في المكتب', NULL, NULL)`
  ).run(crypto.randomUUID(), loanCheque1, now + 61, now + 61);
  db.prepare(
    `INSERT INTO incoming_loan_cheque_events VALUES (?, ?, 2, 'Deposited', ?, ?, 'REM-BNA-01', 'إيداع للتحصيل البنكي', NULL, NULL)`
  ).run(crypto.randomUUID(), loanCheque1, now + 62, now + 62);
  db.prepare(
    `INSERT INTO incoming_loan_cheque_events VALUES (?, ?, 3, 'Collected', ?, ?, 'ENC-BNA-8841', 'تأكيد التحصيل في SDC', ?, ?)`
  ).run(crypto.randomUUID(), loanCheque1, now + 63, now + 63, sdcLoanRec, SDC_ACCOUNT_ID);

  // Incoming Loan Cheque #2 (Uncollected -> must appear in blocked items!)
  const loanCheque2 = crypto.randomUUID();
  db.prepare(
    `INSERT INTO incoming_loan_cheques VALUES (?, ?, '990315', ?, 50000000, 50000000, 50000000, ?, ?, ?, 'LN-BNA-2026-79', 'إقامة الياسمين', 'B-12', ?)`
  ).run(loanCheque2, bankId, d3, client1Id, file1, promoterId, now + 70);
  db.prepare(
    `INSERT INTO incoming_loan_cheque_events VALUES (?, ?, 1, 'Received', ?, ?, 'LN-BNA-2026-79', 'في انتظار الإيداع للتحصيل', NULL, NULL)`
  ).run(crypto.randomUUID(), loanCheque2, now + 71, now + 71);

  // Allocations to client1 for promoterId
  const allocDirectId = crypto.randomUUID();
  const allocLoanId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO sdc_client_ledger_entries VALUES (?, ?, ?, ?, 'Allocation', 'Receipt', 15000000, ?, ?, 'ALL-DIR-01', 'تخصيص التسبيق الشخصي', NULL)`
  ).run(allocDirectId, client1Id, SDC_ACCOUNT_ID, sdcDirectRec, d1, now + 80);
  db.prepare(
    `INSERT INTO sdc_client_ledger_contexts VALUES (?, ?, ?, ?, 'إقامة الياسمين', 'A-04')`
  ).run(allocDirectId, file1, promoterId, promoterId);

  db.prepare(
    `INSERT INTO sdc_client_ledger_entries VALUES (?, ?, ?, ?, 'Allocation', 'Receipt', 60000000, ?, ?, 'ALL-LN-01', 'تخصيص مبلغ القرض المحصل', NULL)`
  ).run(allocLoanId, client1Id, SDC_ACCOUNT_ID, sdcLoanRec, d2, now + 85);
  db.prepare(
    `INSERT INTO sdc_client_ledger_contexts VALUES (?, ?, ?, ?, 'إقامة الياسمين', 'A-04')`
  ).run(allocLoanId, file1, promoterId, promoterId);

  // Office Deposit (SDC) linked to sdcDepositRec -> TaxVerified -> SettlementPrepared (Tax 50,000 + Net 200,000 eligible for Promoter batch consolidation!)
  const depositId = crypto.randomUUID();
  const taxVerifId = crypto.randomUUID();
  const settlementId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO office_deposits VALUES (?, ?, ?, ?, ?, ?, 25000000, ?, 'DEP-2026-009', 'وديعة ثمن مع توقيف ضريبي', ?, 'SettlementPrepared', ?)`
  ).run(depositId, SDC_ACCOUNT_ID, file2, client2Id, promoterId, promoterId, d2, now + 90, sdcDepositRec);
  db.prepare(
    `INSERT INTO tax_verifications VALUES (?, ?, 'ATTEST-FISC-2026-77', ?, ?, 5000000, 'كشف ضرائب مستحق بقيمة 50,000 دج', ?)`
  ).run(taxVerifId, depositId, d3, taxOfficeId, now + 95);
  db.prepare(
    `INSERT INTO deposit_settlements VALUES (?, ?, ?, 25000000, 5000000, 20000000, ?)`
  ).run(settlementId, depositId, taxVerifId, now + 100);
  db.prepare(
    `INSERT INTO deposit_settlement_cheques VALUES (?, ?, ?, ?, 'Tax', 5000000, ?)`
  ).run(crypto.randomUUID(), settlementId, SDC_ACCOUNT_ID, taxOfficeId, now + 101);
  db.prepare(
    `INSERT INTO deposit_settlement_cheques VALUES (?, ?, ?, ?, 'Net', 20000000, ?)`
  ).run(crypto.randomUUID(), settlementId, SDC_ACCOUNT_ID, promoterId, now + 102);

  // Party-File Roles
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'Client', ?)`).run(crypto.randomUUID(), client1Id, file1, now);
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'Promoter', ?)`).run(crypto.randomUUID(), promoterId, file1, now);
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'Bank', ?)`).run(crypto.randomUUID(), bankId, file1, now);
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'Depositor', ?)`).run(crypto.randomUUID(), client2Id, file2, now);
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'RightsHolder', ?)`).run(crypto.randomUUID(), promoterId, file2, now);
  db.prepare(`INSERT OR IGNORE INTO party_file_roles VALUES (?, ?, ?, 'TaxCollector', ?)`).run(crypto.randomUUID(), taxOfficeId, file2, now);
}
