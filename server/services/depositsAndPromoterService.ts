import crypto from 'node:crypto';
import type { DatabaseSync } from 'node:sqlite';
import { addCentimes, parseMoneyCentimes, subCentimes, formatDzd } from '../money.js';
import { OPN_ACCOUNT_ID, SDC_ACCOUNT_ID } from '../schema.js';
import { cleanOptionalText, cleanRequiredText, getAccountIdByCode, validateIsoDate } from './coreService.js';
import type {
  AccountCode,
  ChequeLifecycleEventType,
  PromoterBlockedItemDto,
  PromoterEligibilityResultDto,
  PromoterEligibleItemDto,
  PromoterLineDecision,
  PromoterReportSnapshotDto,
} from '../types.js';
import { getWorkspaceSnapshot } from './coreService.js';

// ---------- Office Deposits & Tax Verification & Deposit Settlement ----------

export function recordOfficeDeposit(
  db: DatabaseSync,
  input: {
    accountCode: AccountCode;
    officeFileId: string;
    depositorPartyId: string;
    rightsHolderPartyId: string;
    beneficiaryPartyId?: string | null;
    originalAmount: string | number;
    occurredOn: string;
    reference: string;
    notes?: string | null;
    sourceLedgerEntryId?: string | null;
  }
): string {
  const accountId = getAccountIdByCode(input.accountCode);
  if (!db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId)) throw new Error('الملف غير موجود.');
  if (!db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.depositorPartyId)) throw new Error('المودِع غير موجود.');
  if (!db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.rightsHolderPartyId)) throw new Error('صاحب الحق غير موجود.');
  if (input.beneficiaryPartyId && !db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.beneficiaryPartyId)) {
    throw new Error('المستفيد غير موجود.');
  }

  const amountCentimes = parseMoneyCentimes(input.originalAmount, { fieldLabel: 'المبلغ الأصلي للوديعة' });
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ الوديعة');
  const reference = cleanRequiredText(input.reference, 120, 'مرجع الوديعة');
  const notes = cleanOptionalText(input.notes, 500, 'ملاحظات الوديعة');

  const dupRef = db
    .prepare(`SELECT id FROM office_deposits WHERE treasury_account_id = ? AND reference = ?`)
    .get(accountId, reference);
  if (dupRef) {
    throw new Error('يوجد بالفعل وديعة بنفس المرجع لهذا الحساب.');
  }

  let sourceLedgerEntryId: string | null = null;
  if (input.accountCode === 'SDC') {
    if (!input.sourceLedgerEntryId) {
      throw new Error('تسجيل وديعة جديدة في حساب الزبائن (SDC) يتطلب تحديد قيد قبض SDC مرحّل مطابق للمبلغ.');
    }
    const src = db
      .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, status FROM ledger_entries WHERE id = ?`)
      .get(input.sourceLedgerEntryId) as
      | { id: string; treasury_account_id: string; direction: string; amount_centimes: number; status: string }
      | undefined;
    if (!src || src.treasury_account_id !== SDC_ACCOUNT_ID || src.status !== 'Posted' || src.direction !== 'Receipt') {
      throw new Error('مصدر الوديعة يجب أن يكون قيد قبض مرحّلاً (Posted Receipt) في حساب SDC.');
    }
    if (src.amount_centimes !== amountCentimes) {
      throw new Error('مبلغ قيد قبض SDC لا يطابق المبلغ الأصلي للوديعة.');
    }
    if (db.prepare(`SELECT id FROM office_deposits WHERE source_ledger_entry_id = ?`).get(src.id)) {
      throw new Error('قيد القبض المحدد مرتبط بوديعة أخرى بالفعل.');
    }
    if (db.prepare(`SELECT id FROM sdc_client_ledger_entries WHERE source_ledger_entry_id = ?`).get(src.id)) {
      throw new Error('قيد القبض المحدد مخصص بالفعل في دفتر الزبائن ولا يمكن استخدامه كمصدر للوديعة.');
    }
    if (db.prepare(`SELECT id FROM sdc_allocation_holds WHERE source_ledger_entry_id = ?`).get(src.id)) {
      throw new Error('قيد القبض المحدد عليه حجز في دفتر الزبائن.');
    }
    if (db.prepare(`SELECT id FROM incoming_loan_cheque_events WHERE sdc_ledger_entry_id = ?`).get(src.id)) {
      throw new Error('قيد القبض المحدد مرتبط بشيك قرض بنكي.');
    }
    sourceLedgerEntryId = src.id;
  } else if (input.sourceLedgerEntryId) {
    throw new Error('مصدر قيد القبض SDC يُربط بودائع حساب SDC فقط.');
  }

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO office_deposits (id, treasury_account_id, office_file_id, depositor_party_id, rights_holder_party_id, beneficiary_party_id, original_amount_centimes, occurred_on, reference, notes, created_at_utc_unix_ms, status, source_ledger_entry_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'PendingTaxVerification', ?)`
  ).run(
    id,
    accountId,
    input.officeFileId,
    input.depositorPartyId,
    input.rightsHolderPartyId,
    input.beneficiaryPartyId || null,
    amountCentimes,
    occurredOn,
    reference,
    notes,
    now,
    sourceLedgerEntryId
  );

  return id;
}

export function verifyDepositTax(
  db: DatabaseSync,
  input: {
    depositId: string;
    documentReference: string;
    documentDate: string;
    taxOfficePartyId: string;
    documentedDebtAmount: string | number;
    notes?: string | null;
  }
): string {
  const deposit = db
    .prepare(`SELECT id, original_amount_centimes, status FROM office_deposits WHERE id = ?`)
    .get(input.depositId) as { id: string; original_amount_centimes: number; status: string } | undefined;
  if (!deposit) throw new Error('الوديعة غير موجودة.');
  if (deposit.status !== 'PendingTaxVerification') {
    throw new Error('يمكن توثيق الحالة الجبائية فقط للودائع التي في حالة انتظار التحقق الجبائي.');
  }
  if (!db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.taxOfficePartyId)) {
    throw new Error('مصالح الضرائب المختارة غير موجودة.');
  }
  const docRef = cleanRequiredText(input.documentReference, 120, 'مرجع الوثيقة الجبائية');
  const docDate = validateIsoDate(input.documentDate, 'تاريخ الوثيقة الجبائية');
  const debtCentimes = parseMoneyCentimes(input.documentedDebtAmount, {
    allowZero: true,
    fieldLabel: 'مبلغ الدين الضريبي الموثق',
  });
  if (debtCentimes > deposit.original_amount_centimes) {
    throw new Error('الدين الضريبي الموثق لا يمكن أن يتجاوز المبلغ الأصلي للوديعة.');
  }
  const notes = cleanOptionalText(input.notes, 300, 'ملاحظات التحقق الجبائي');

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO tax_verifications (id, deposit_id, document_reference, document_date, tax_office_party_id, documented_debt_amount_centimes, notes, verified_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(id, deposit.id, docRef, docDate, input.taxOfficePartyId, debtCentimes, notes, now);

  db.prepare(`UPDATE office_deposits SET status = 'TaxVerified' WHERE id = ?`).run(deposit.id);
  return id;
}

export function prepareDepositSettlement(db: DatabaseSync, input: { depositId: string }): string {
  const deposit = db
    .prepare(`SELECT id, treasury_account_id, rights_holder_party_id, original_amount_centimes, status FROM office_deposits WHERE id = ?`)
    .get(input.depositId) as
    | { id: string; treasury_account_id: string; rights_holder_party_id: string; original_amount_centimes: number; status: string }
    | undefined;
  if (!deposit) throw new Error('الوديعة غير موجودة.');
  if (deposit.status !== 'TaxVerified') {
    throw new Error('لا يمكن تحضير التسوية وشيكات الصرف إلا بعد التحقق الجبائي الموثق للوديعة.');
  }

  const tv = db
    .prepare(`SELECT id, tax_office_party_id, documented_debt_amount_centimes FROM tax_verifications WHERE deposit_id = ?`)
    .get(deposit.id) as { id: string; tax_office_party_id: string; documented_debt_amount_centimes: number } | undefined;
  if (!tv) throw new Error('وثيقة التحقق الجبائي مفقودة.');

  const taxAmount = tv.documented_debt_amount_centimes;
  const netAmount = subCentimes(deposit.original_amount_centimes, taxAmount);
  if (taxAmount === 0 && netAmount === 0) {
    throw new Error('قيمة التسوية لا يمكن أن تكون صفراً بالكامل.');
  }

  const now = Date.now();
  const settlementId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO deposit_settlements (id, deposit_id, tax_verification_id, original_amount_centimes, tax_amount_centimes, net_amount_centimes, created_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, ?)`
  ).run(settlementId, deposit.id, tv.id, deposit.original_amount_centimes, taxAmount, netAmount, now);

  // Create Tax cheque ONLY when taxAmount > 0
  if (taxAmount > 0) {
    db.prepare(
      `INSERT INTO deposit_settlement_cheques (id, settlement_id, treasury_account_id, payee_party_id, cheque_type, amount_centimes, created_at_utc_unix_ms)
       VALUES (?, ?, ?, ?, 'Tax', ?, ?)`
    ).run(crypto.randomUUID(), settlementId, deposit.treasury_account_id, tv.tax_office_party_id, taxAmount, now);
  }

  // Create Net cheque ONLY when netAmount > 0
  if (netAmount > 0) {
    db.prepare(
      `INSERT INTO deposit_settlement_cheques (id, settlement_id, treasury_account_id, payee_party_id, cheque_type, amount_centimes, created_at_utc_unix_ms)
       VALUES (?, ?, ?, ?, 'Net', ?, ?)`
    ).run(crypto.randomUUID(), settlementId, deposit.treasury_account_id, deposit.rights_holder_party_id, netAmount, now);
  }

  db.prepare(`UPDATE office_deposits SET status = 'SettlementPrepared' WHERE id = ?`).run(deposit.id);
  return settlementId;
}

export function recordDepositSettlementChequeEvent(
  db: DatabaseSync,
  input: {
    chequeId: string;
    eventType: ChequeLifecycleEventType;
    chequeNumber?: string | null;
    chequeDate?: string | null;
    evidenceReference?: string | null;
    notes?: string | null;
    treasuryLedgerEntryId?: string | null;
  }
): string {
  const cheque = db
    .prepare(
      `SELECT c.id, c.settlement_id, c.treasury_account_id, c.cheque_type, c.amount_centimes, s.deposit_id
       FROM deposit_settlement_cheques c
       INNER JOIN deposit_settlements s ON s.id = c.settlement_id
       WHERE c.id = ?`
    )
    .get(input.chequeId) as
    | {
        id: string;
        settlement_id: string;
        treasury_account_id: string;
        cheque_type: 'Tax' | 'Net';
        amount_centimes: number;
        deposit_id: string;
      }
    | undefined;
  if (!cheque) throw new Error('شيك تسوية الوديعة غير موجود.');

  const batchReservation = db
    .prepare(`SELECT 1 FROM deposit_settlement_cheque_batch_events WHERE cheque_id = ?`)
    .get(cheque.id);
  if (batchReservation) {
    throw new Error('تم حجز شيك الصافي هذا داخل دفعة مرقٍ ولا يمكن إدارته أو صرفه بشكل منفرد.');
  }

  const events = db
    .prepare(`SELECT sequence, event_type FROM deposit_settlement_cheque_events WHERE cheque_id = ? ORDER BY sequence ASC`)
    .all(cheque.id) as Array<{ sequence: number; event_type: ChequeLifecycleEventType }>;
  const last = events[events.length - 1];
  const nextSeq = (last?.sequence ?? 0) + 1;

  if (!last) {
    if (input.eventType !== 'Issued') {
      throw new Error('أول حدث لشيك التسوية يجب أن يكون إصدار الشيك (Issued).');
    }
  } else {
    const allowed: Record<ChequeLifecycleEventType, ChequeLifecycleEventType[]> = {
      Issued: ['Delivered', 'Returned', 'Rejected', 'Cancelled'],
      Delivered: ['Cleared', 'Returned', 'Rejected'],
      Cleared: [],
      Returned: [],
      Rejected: [],
      Cancelled: [],
    };
    if (!allowed[last.event_type].includes(input.eventType)) {
      throw new Error(`انتقال غير مسموح من '${last.event_type}' إلى '${input.eventType}'.`);
    }
  }

  let chequeNumber: string | null = null;
  let chequeDate: string | null = null;
  let evidenceRef: string | null = null;
  let notes = cleanOptionalText(input.notes, 300, 'الملاحظات');
  let ledgerEntryId: string | null = null;

  if (input.eventType === 'Issued') {
    chequeNumber = cleanRequiredText(input.chequeNumber, 40, 'رقم الشيك');
    chequeDate = validateIsoDate(input.chequeDate, 'تاريخ الشيك');
  } else if (input.eventType === 'Delivered') {
    evidenceRef = cleanRequiredText(input.evidenceReference, 160, 'مرجع إثبات التسليم');
  } else if (input.eventType === 'Cleared') {
    evidenceRef = cleanRequiredText(input.evidenceReference, 160, 'مرجع إثبات التحصيل/الصرف');
    if (!input.treasuryLedgerEntryId) {
      throw new Error('تأكيد صرف الشيك يتطلب ربطه بقيد صرف مرحّل مطابق في نفس الحساب.');
    }
    const ledger = db
      .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, status FROM ledger_entries WHERE id = ?`)
      .get(input.treasuryLedgerEntryId) as
      | { id: string; treasury_account_id: string; direction: string; amount_centimes: number; status: string }
      | undefined;
    if (
      !ledger ||
      ledger.treasury_account_id !== cheque.treasury_account_id ||
      ledger.status !== 'Posted' ||
      ledger.direction !== 'Disbursement' ||
      ledger.amount_centimes !== cheque.amount_centimes
    ) {
      throw new Error('قيد الصرف يجب أن يكون مرحّلاً (Posted Disbursement) في نفس الحساب وبنفس مبلغ الشيك تماماً.');
    }
    ledgerEntryId = ledger.id;
  } else {
    notes = cleanRequiredText(input.notes, 300, 'سبب الإرجاع أو الرفض أو الإلغاء');
  }

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO deposit_settlement_cheque_events (id, cheque_id, treasury_account_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, cheque_number, cheque_date, evidence_reference, notes, treasury_ledger_entry_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(
    id,
    cheque.id,
    cheque.treasury_account_id,
    nextSeq,
    input.eventType,
    now,
    now,
    chequeNumber,
    chequeDate,
    evidenceRef,
    notes,
    ledgerEntryId
  );

  // Check if all cheques in this settlement are now Cleared or PaidThroughPromoterBatch
  refreshDepositSettlementCompletion(db, cheque.settlement_id, cheque.deposit_id);
  return id;
}

function refreshDepositSettlementCompletion(db: DatabaseSync, settlementId: string, depositId: string): void {
  const cheques = db
    .prepare(`SELECT id FROM deposit_settlement_cheques WHERE settlement_id = ?`)
    .all(settlementId) as Array<{ id: string }>;
  if (cheques.length === 0) return;

  const allCompleted = cheques.every((c) => {
    const clearedIndiv = db
      .prepare(`SELECT 1 FROM deposit_settlement_cheque_events WHERE cheque_id = ? AND event_type = 'Cleared'`)
      .get(c.id);
    const paidBatch = db
      .prepare(`SELECT 1 FROM deposit_settlement_cheque_batch_events WHERE cheque_id = ? AND event_type = 'PaidThroughPromoterBatch'`)
      .get(c.id);
    return Boolean(clearedIndiv || paidBatch);
  });

  if (allCompleted) {
    db.prepare(`UPDATE office_deposits SET status = 'Settled' WHERE id = ? AND status = 'SettlementPrepared'`).run(depositId);
  }
}

// ---------- Promoter Payment Eligibility & Batches ----------

export function extractPromoterEligibility(
  db: DatabaseSync,
  input: { promoterPartyId: string; periodStart: string; periodEnd: string }
): PromoterEligibilityResultDto {
  const periodStart = validateIsoDate(input.periodStart, 'بداية الفترة');
  const periodEnd = validateIsoDate(input.periodEnd, 'نهاية الفترة');
  if (periodEnd < periodStart) {
    throw new Error('تاريخ نهاية الفترة يجب أن يكون بعد أو يساوي تاريخ البداية.');
  }

  const promoter = db.prepare(`SELECT id, display_name FROM parties WHERE id = ?`).get(input.promoterPartyId) as
    | { id: string; display_name: string }
    | undefined;
  if (!promoter) throw new Error('طرف المرقي غير موجود.');

  const snap = getWorkspaceSnapshot(db);
  const sdcReceiptsInPeriod = snap.sdcLedgerEntries.filter(
    (e) => e.status === 'Posted' && e.direction === 'Receipt' && e.occurredOn >= periodStart && e.occurredOn <= periodEnd
  );
  const receiptById = new Map(sdcReceiptsInPeriod.map((r) => [r.id, r]));

  const depositSourceIds = new Set(
    snap.officeDeposits.map((d) => d.sourceLedgerEntryId).filter(Boolean) as string[]
  );

  // Precompute corrections & approved reservations on allocations
  const correctionSumByAlloc = new Map<string, number>();
  for (const ce of snap.sdcClientEntries) {
    if (ce.entryType === 'Correction' && ce.reversesEntryId) {
      correctionSumByAlloc.set(
        ce.reversesEntryId,
        addCentimes(correctionSumByAlloc.get(ce.reversesEntryId) ?? 0, ce.amountCentimes)
      );
    }
  }
  const reservedSumByAlloc = new Map<string, number>();
  for (const batch of snap.promoterBatches) {
    if (batch.status !== 'Approved') continue;
    for (const line of batch.lines) {
      if (line.lineKind === 'Allocation' && line.allocationEntryId && line.decision === 'Included') {
        reservedSumByAlloc.set(
          line.allocationEntryId,
          addCentimes(reservedSumByAlloc.get(line.allocationEntryId) ?? 0, line.proposedAmountCentimes)
        );
      }
    }
  }

  const collectedLoanBySource = new Map(
    snap.incomingLoanCheques
      .filter((c) => c.collectedSdcEntryId)
      .map((c) => [c.collectedSdcEntryId!, c])
  );

  const eligible: PromoterEligibleItemDto[] = [];
  const blocked: PromoterBlockedItemDto[] = [];

  // 1) Allocations for promoter
  for (const ce of snap.sdcClientEntries) {
    if (
      ce.entryType !== 'Allocation' ||
      ce.promoterPartyId !== promoter.id ||
      ce.occurredOn < periodStart ||
      ce.occurredOn > periodEnd
    ) {
      continue;
    }
    const source = receiptById.get(ce.sourceLedgerEntryId);
    if (!source) continue;
    if (depositSourceIds.has(source.id)) continue;

    const corrected = correctionSumByAlloc.get(ce.id) ?? 0;
    const reserved = reservedSumByAlloc.get(ce.id) ?? 0;
    const available = subCentimes(subCentimes(ce.amountCentimes, corrected), reserved);
    if (available <= 0) continue;

    if (!ce.officeFileId || !ce.officeFileReference) {
      blocked.push({
        kind: 'تخصيص زبون',
        reference: source.reference || ce.id.slice(0, 8),
        officeFileReference: null,
        amountCentimes: available,
        reason: 'التخصيص لا يرتبط بملف توثيق صالح؛ يلزم استكمال مرجع الملف قبل إدراجه في دفعة المرقي.',
      });
      continue;
    }

    const loanCheque = collectedLoanBySource.get(source.id);
    if (loanCheque) {
      const mismatch =
        loanCheque.borrowerPartyId !== ce.partyId ||
        loanCheque.officeFileId !== ce.officeFileId ||
        (loanCheque.promoterPartyId !== null && loanCheque.promoterPartyId !== promoter.id);
      if (mismatch) {
        blocked.push({
          kind: 'شيك قرض بنكي محصل',
          reference: loanCheque.chequeNumber,
          officeFileReference: ce.officeFileReference,
          amountCentimes: available,
          reason: 'بيانات شيك القرض لا تتطابق مع الزبون أو الملف أو المرقي المسجل في التخصيص.',
        });
        continue;
      }
    }

    eligible.push({
      candidateKey: `ALLOC:${ce.id}`,
      sourceType: loanCheque ? 'BankLoanAllocation' : 'ClientReceiptAllocation',
      allocationEntryId: ce.id,
      depositId: null,
      settlementChequeId: null,
      sourceLedgerEntryId: source.id,
      clientPartyId: ce.partyId,
      clientName: ce.partyName,
      officeFileId: ce.officeFileId,
      officeFileReference: ce.officeFileReference,
      projectReference: ce.projectReference ?? loanCheque?.projectReference ?? null,
      propertyUnitReference: ce.propertyUnitReference ?? loanCheque?.propertyUnitReference ?? null,
      sourceDate: source.occurredOn,
      allocationDate: ce.occurredOn,
      sourceReference: source.reference || source.evidenceReference || source.id.slice(0, 8),
      fundingReference: loanCheque ? `${loanCheque.chequeNumber} | ${loanCheque.loanReference}` : null,
      fundingPartyName: loanCheque ? loanCheque.bankName : null,
      sourceAmountCentimes: source.amountCentimes,
      originalAllocatedAmountCentimes: ce.amountCentimes,
      correctedAmountCentimes: corrected,
      reservedCentimes: reserved,
      availableAmountCentimes: available,
    });
  }

  // 2) Uncollected bank loan cheques in period (informational blocker)
  for (const lc of snap.incomingLoanCheques) {
    if (
      lc.promoterPartyId === promoter.id &&
      lc.chequeDate >= periodStart &&
      lc.chequeDate <= periodEnd &&
      lc.currentStatus !== 'Collected'
    ) {
      blocked.push({
        kind: 'شيك قرض بنكي',
        reference: lc.chequeNumber,
        officeFileReference: lc.officeFileReference,
        amountCentimes: lc.chequeAmountCentimes,
        reason: `الشيك في حالة (${lc.currentStatus}) ولم يُحصّل بعد في حساب SDC؛ لا يجوز إدراجه في دفعة المرقي.`,
      });
    }
  }

  // 3) SDC Deposits Net Cheques (Consolidation)
  for (const dep of snap.officeDeposits) {
    if (
      dep.accountCode !== 'SDC' ||
      dep.occurredOn < periodStart ||
      dep.occurredOn > periodEnd ||
      dep.rightsHolderPartyId !== promoter.id ||
      (dep.beneficiaryPartyId && dep.beneficiaryPartyId !== promoter.id)
    ) {
      continue;
    }
    const netAmount =
      dep.settlement?.netAmountCentimes ??
      (dep.taxVerification ? subCentimes(dep.originalAmountCentimes, dep.taxVerification.documentedDebtAmountCentimes) : dep.originalAmountCentimes);
    if (netAmount <= 0) continue;

    const netCheque = dep.settlement?.cheques.find((c) => c.chequeType === 'Net');
    let blockedReason: string | null = null;
    if (dep.status === 'PendingTaxVerification') {
      blockedReason = 'الوديعة لم تستكمل التحقق الجبائي؛ لا يمكن اعتماد صافي نهائي.';
    } else if (dep.status === 'TaxVerified') {
      blockedReason = 'تم التحقق الجبائي لكن لم تُحضّر تسوية الوديعة وشيك الصافي بعد.';
    } else if (dep.status === 'Settled') {
      blockedReason = 'تمت تسوية الوديعة؛ لا يجوز إعادة إدراج صافيها في دفعة أخرى.';
    } else if (dep.status === 'Cancelled') {
      blockedReason = 'الوديعة ملغاة.';
    } else if (!netCheque) {
      blockedReason = 'لا يوجد شيك صافٍ موجب مرتبط بالتسوية.';
    } else if (netCheque.events.length > 0) {
      blockedReason = 'بدأت دورة شيك الصافي بصورة فردية؛ لا يجوز إدراجه في دفعة مجمعة.';
    } else if (netCheque.batchEvents.length > 0) {
      blockedReason = 'شيك الصافي محجوز أو مدفوع من خلال دفعة مرقٍ سابقة.';
    } else if (!dep.sourceLedgerEntryId) {
      blockedReason = 'الوديعة لا ترتبط بقيد قبض SDC مصدر.';
    }

    if (blockedReason) {
      blocked.push({
        kind: 'صافي وديعة',
        reference: dep.reference,
        officeFileReference: dep.officeFileReference,
        amountCentimes: netAmount,
        reason: blockedReason,
      });
    } else if (netCheque && dep.sourceLedgerEntryId) {
      const source = snap.sdcLedgerEntries.find((e) => e.id === dep.sourceLedgerEntryId);
      eligible.push({
        candidateKey: `NET:${netCheque.id}`,
        sourceType: 'DepositNet',
        allocationEntryId: null,
        depositId: dep.id,
        settlementChequeId: netCheque.id,
        sourceLedgerEntryId: dep.sourceLedgerEntryId,
        clientPartyId: null,
        clientName: null,
        officeFileId: dep.officeFileId,
        officeFileReference: dep.officeFileReference,
        projectReference: null,
        propertyUnitReference: null,
        sourceDate: dep.occurredOn,
        allocationDate: null,
        sourceReference: dep.reference,
        fundingReference: source?.reference ?? null,
        fundingPartyName: dep.depositorName,
        sourceAmountCentimes: dep.originalAmountCentimes,
        originalAllocatedAmountCentimes: dep.originalAmountCentimes,
        correctedAmountCentimes: dep.settlement!.taxAmountCentimes,
        reservedCentimes: 0,
        availableAmountCentimes: netAmount,
      });
    }
  }

  const totalEligibleCentimes = eligible.reduce((acc, i) => addCentimes(acc, i.availableAmountCentimes), 0);
  return {
    promoterPartyId: promoter.id,
    promoterName: promoter.display_name,
    periodStart,
    periodEnd,
    eligibleItems: eligible,
    blockedItems: blocked,
    totalEligibleCentimes,
  };
}

export function createPromoterDraftBatch(
  db: DatabaseSync,
  input: {
    promoterPartyId: string;
    periodStart: string;
    periodEnd: string;
    selectedCandidateKeys: string[];
  }
): string {
  if (!input.selectedCandidateKeys || input.selectedCandidateKeys.length === 0) {
    throw new Error('يجب تحديد عنصر مؤهل واحد على الأقل لإنشاء مسودة الدفعة.');
  }
  const uniqueKeys = Array.from(new Set(input.selectedCandidateKeys));
  if (uniqueKeys.length !== input.selectedCandidateKeys.length) {
    throw new Error('لا يُسمح بتكرار نفس السطر في الدفعة.');
  }

  const eligibility = extractPromoterEligibility(db, {
    promoterPartyId: input.promoterPartyId,
    periodStart: input.periodStart,
    periodEnd: input.periodEnd,
  });

  const byKey = new Map(eligibility.eligibleItems.map((c) => [c.candidateKey, c]));
  const selected: PromoterEligibleItemDto[] = [];
  for (const key of uniqueKeys) {
    const item = byKey.get(key);
    if (!item) {
      throw new Error('أحد العناصر المختارة لم يعد مؤهلاً؛ يرجى تحديث قائمة الأهلية.');
    }
    selected.push(item);
  }

  // Prevent duplicate inclusion in an existing non-cancelled Draft/Approved batch
  for (const item of selected) {
    if (item.allocationEntryId) {
      const existingDraft = db
        .prepare(
          `SELECT 1 FROM promoter_payment_batch_lines l
           INNER JOIN promoter_payment_batches b ON b.id = l.batch_id
           WHERE l.allocation_entry_id = ? AND b.status = 'Draft'`
        )
        .get(item.allocationEntryId);
      if (existingDraft) {
        throw new Error(`التخصيص (${item.sourceReference}) مدرج بالفعل في مسودة دفعة أخرى قيد المراجعة.`);
      }
    }
    if (item.settlementChequeId) {
      const existingNetDraft = db
        .prepare(
          `SELECT 1 FROM promoter_payment_batch_deposit_net_lines l
           INNER JOIN promoter_payment_batches b ON b.id = l.batch_id
           WHERE l.settlement_cheque_id = ? AND b.status = 'Draft' AND l.decision = 'Included'`
        )
        .get(item.settlementChequeId);
      if (existingNetDraft) {
        throw new Error(`صافي الوديعة (${item.sourceReference}) مدرج بالفعل في مسودة دفعة أخرى.`);
      }
    }
  }

  const now = Date.now();
  const batchId = crypto.randomUUID();
  const initialTotal = selected.reduce((acc, i) => addCentimes(acc, i.availableAmountCentimes), 0);

  db.prepare(
    `INSERT INTO promoter_payment_batches (id, promoter_party_id, treasury_account_id, period_start, period_end, status, total_amount_centimes, created_at_utc_unix_ms, approved_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, 'Draft', ?, ?, NULL)`
  ).run(batchId, input.promoterPartyId, SDC_ACCOUNT_ID, eligibility.periodStart, eligibility.periodEnd, initialTotal, now);

  for (const item of selected) {
    if (item.sourceType === 'DepositNet' && item.depositId && item.settlementChequeId) {
      const lineId = crypto.randomUUID();
      db.prepare(
        `INSERT INTO promoter_payment_batch_deposit_net_lines
         (id, batch_id, deposit_id, settlement_cheque_id, source_ledger_entry_id, treasury_account_id, office_file_id, source_date, source_reference, funding_reference, funding_party_name, source_amount_centimes, tax_amount_centimes, net_amount_centimes, available_at_draft_centimes, proposed_amount_centimes, reserved_at_approval_centimes, available_at_approval_centimes, decision, review_reason)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL, NULL, 'Included', NULL)`
      ).run(
        lineId,
        batchId,
        item.depositId,
        item.settlementChequeId,
        item.sourceLedgerEntryId,
        SDC_ACCOUNT_ID,
        item.officeFileId,
        item.sourceDate,
        item.sourceReference,
        item.fundingReference,
        item.fundingPartyName,
        item.sourceAmountCentimes,
        item.correctedAmountCentimes,
        item.availableAmountCentimes,
        item.availableAmountCentimes,
        item.availableAmountCentimes
      );
      db.prepare(
        `INSERT INTO promoter_payment_batch_deposit_net_line_events (id, batch_id, line_id, sequence, event_type, previous_decision, new_decision, previous_amount_centimes, new_amount_centimes, reason, recorded_at_utc_unix_ms)
         VALUES (?, ?, ?, 1, 'Reviewed', NULL, 'Included', ?, ?, NULL, ?)`
      ).run(crypto.randomUUID(), batchId, lineId, item.availableAmountCentimes, item.availableAmountCentimes, now);
    } else if (item.allocationEntryId && item.clientPartyId && item.clientName && item.allocationDate) {
      const lineId = crypto.randomUUID();
      db.prepare(
        `INSERT INTO promoter_payment_batch_lines
         (id, batch_id, allocation_entry_id, source_ledger_entry_id, treasury_account_id, client_party_id, office_file_id, source_type, client_name, office_file_reference, project_reference, property_unit_reference, source_date, allocation_date, source_reference, funding_reference, funding_party_name, source_amount_centimes, original_allocated_amount_centimes, corrected_amount_centimes, reserved_before_draft_centimes, available_at_draft_centimes, proposed_amount_centimes, corrected_at_approval_centimes, reserved_at_approval_centimes, available_at_approval_centimes, decision, review_reason)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL, NULL, NULL, 'Included', NULL)`
      ).run(
        lineId,
        batchId,
        item.allocationEntryId,
        item.sourceLedgerEntryId,
        SDC_ACCOUNT_ID,
        item.clientPartyId,
        item.officeFileId,
        item.sourceType,
        item.clientName,
        item.officeFileReference,
        item.projectReference,
        item.propertyUnitReference,
        item.sourceDate,
        item.allocationDate,
        item.sourceReference,
        item.fundingReference,
        item.fundingPartyName,
        item.sourceAmountCentimes,
        item.originalAllocatedAmountCentimes,
        item.correctedAmountCentimes,
        item.reservedCentimes,
        item.availableAmountCentimes,
        item.availableAmountCentimes
      );
      db.prepare(
        `INSERT INTO promoter_payment_batch_line_events (id, batch_id, line_id, sequence, event_type, previous_decision, new_decision, previous_amount_centimes, new_amount_centimes, reason, recorded_at_utc_unix_ms)
         VALUES (?, ?, ?, 1, 'Reviewed', NULL, 'Included', ?, ?, NULL, ?)`
      ).run(crypto.randomUUID(), batchId, lineId, item.availableAmountCentimes, item.availableAmountCentimes, now);
    }
  }

  return batchId;
}

export function reviewPromoterBatchLine(
  db: DatabaseSync,
  input: {
    batchId: string;
    lineId: string;
    lineKind: 'Allocation' | 'DepositNet';
    decision: PromoterLineDecision;
    proposedAmount?: string | number | null;
    reason?: string | null;
  }
): void {
  const batch = db.prepare(`SELECT id, status FROM promoter_payment_batches WHERE id = ?`).get(input.batchId) as
    | { id: string; status: string }
    | undefined;
  if (!batch) throw new Error('الدفعة غير موجودة.');
  if (batch.status !== 'Draft') {
    throw new Error('يمكن مراجعة الأسطر فقط عندما تكون الدفعة في حالة مسودة (Draft).');
  }

  const reason = cleanOptionalText(input.reason, 300, 'سبب المراجعة');
  const now = Date.now();

  if (input.lineKind === 'DepositNet') {
    const line = db
      .prepare(`SELECT * FROM promoter_payment_batch_deposit_net_lines WHERE id = ? AND batch_id = ?`)
      .get(input.lineId, batch.id) as
      | { id: string; net_amount_centimes: number; proposed_amount_centimes: number; decision: PromoterLineDecision }
      | undefined;
    if (!line) throw new Error('سطر صافي الوديعة غير موجود في هذه المسودة.');

    if (input.proposedAmount != null && String(input.proposedAmount).trim().length > 0) {
      const parsed = parseMoneyCentimes(input.proposedAmount, { fieldLabel: 'المبلغ المقترح' });
      if (parsed !== line.net_amount_centimes) {
        throw new Error('سطر صافي الوديعة غير قابل للتجزئة؛ يجب إدراجه بكامل مبلغه الصافي أو استبعاده/تأجيله.');
      }
    }
    if ((input.decision === 'Excluded' || input.decision === 'Deferred') && !reason) {
      throw new Error('سبب المراجعة إجباري عند استبعاد أو تأجيل السطر.');
    }

    const seqRow = db
      .prepare(`SELECT COALESCE(MAX(sequence), 0) AS maxSeq FROM promoter_payment_batch_deposit_net_line_events WHERE line_id = ?`)
      .get(line.id) as { maxSeq: number };

    db.prepare(`UPDATE promoter_payment_batch_deposit_net_lines SET decision = ?, review_reason = ? WHERE id = ?`).run(
      input.decision,
      reason,
      line.id
    );
    db.prepare(
      `INSERT INTO promoter_payment_batch_deposit_net_line_events (id, batch_id, line_id, sequence, event_type, previous_decision, new_decision, previous_amount_centimes, new_amount_centimes, reason, recorded_at_utc_unix_ms)
       VALUES (?, ?, ?, ?, 'Reviewed', ?, ?, ?, ?, ?, ?)`
    ).run(
      crypto.randomUUID(),
      batch.id,
      line.id,
      seqRow.maxSeq + 1,
      line.decision,
      input.decision,
      line.proposed_amount_centimes,
      line.proposed_amount_centimes,
      reason,
      now
    );
  } else {
    const line = db
      .prepare(`SELECT * FROM promoter_payment_batch_lines WHERE id = ? AND batch_id = ?`)
      .get(input.lineId, batch.id) as
      | { id: string; available_at_draft_centimes: number; proposed_amount_centimes: number; decision: PromoterLineDecision }
      | undefined;
    if (!line) throw new Error('سطر التخصيص غير موجود في هذه المسودة.');

    let newProposed = line.proposed_amount_centimes;
    if (input.proposedAmount != null && String(input.proposedAmount).trim().length > 0) {
      newProposed = parseMoneyCentimes(input.proposedAmount, { fieldLabel: 'المبلغ المقترح' });
    }
    if (newProposed <= 0 || newProposed > line.available_at_draft_centimes) {
      throw new Error(`المبلغ المقترح يجب أن يكون بين 0.01 و ${formatDzd(line.available_at_draft_centimes)} دج.`);
    }
    const isPartial = input.decision === 'Included' && newProposed < line.available_at_draft_centimes;
    if ((input.decision === 'Excluded' || input.decision === 'Deferred' || isPartial) && !reason) {
      throw new Error('سبب المراجعة إجباري عند الاستبعاد أو التأجيل أو التضمين الجزئي.');
    }

    const seqRow = db
      .prepare(`SELECT COALESCE(MAX(sequence), 0) AS maxSeq FROM promoter_payment_batch_line_events WHERE line_id = ?`)
      .get(line.id) as { maxSeq: number };

    db.prepare(`UPDATE promoter_payment_batch_lines SET decision = ?, proposed_amount_centimes = ?, review_reason = ? WHERE id = ?`).run(
      input.decision,
      newProposed,
      reason,
      line.id
    );
    db.prepare(
      `INSERT INTO promoter_payment_batch_line_events (id, batch_id, line_id, sequence, event_type, previous_decision, new_decision, previous_amount_centimes, new_amount_centimes, reason, recorded_at_utc_unix_ms)
       VALUES (?, ?, ?, ?, 'Reviewed', ?, ?, ?, ?, ?, ?)`
    ).run(crypto.randomUUID(), batch.id, line.id, seqRow.maxSeq + 1, line.decision, input.decision, line.proposed_amount_centimes, newProposed, reason, now);
  }

  // Recalculate draft total
  const allocSum = (
    db
      .prepare(`SELECT COALESCE(SUM(proposed_amount_centimes), 0) AS s FROM promoter_payment_batch_lines WHERE batch_id = ? AND decision = 'Included'`)
      .get(batch.id) as { s: number }
  ).s;
  const netSum = (
    db
      .prepare(`SELECT COALESCE(SUM(proposed_amount_centimes), 0) AS s FROM promoter_payment_batch_deposit_net_lines WHERE batch_id = ? AND decision = 'Included'`)
      .get(batch.id) as { s: number }
  ).s;
  db.prepare(`UPDATE promoter_payment_batches SET total_amount_centimes = ? WHERE id = ?`).run(
    addCentimes(allocSum, netSum),
    batch.id
  );
}

export function approvePromoterBatch(db: DatabaseSync, input: { batchId: string }): void {
  const batch = db.prepare(`SELECT * FROM promoter_payment_batches WHERE id = ?`).get(input.batchId) as
    | { id: string; promoter_party_id: string; treasury_account_id: string; status: string }
    | undefined;
  if (!batch) throw new Error('الدفعة غير موجودة.');
  if (batch.status !== 'Draft') {
    throw new Error('يمكن اعتماد المسودات (Draft) فقط.');
  }

  const includedAllocLines = db
    .prepare(`SELECT * FROM promoter_payment_batch_lines WHERE batch_id = ? AND decision = 'Included'`)
    .all(batch.id) as Array<{
    id: string;
    allocation_entry_id: string;
    available_at_draft_centimes: number;
    proposed_amount_centimes: number;
  }>;

  const includedNetLines = db
    .prepare(`SELECT * FROM promoter_payment_batch_deposit_net_lines WHERE batch_id = ? AND decision = 'Included'`)
    .all(batch.id) as Array<{
    id: string;
    settlement_cheque_id: string;
    net_amount_centimes: number;
    proposed_amount_centimes: number;
  }>;

  if (includedAllocLines.length === 0 && includedNetLines.length === 0) {
    throw new Error('يجب أن تحتوي الدفعة المعتمدة على سطر مضمّن (Included) واحد على الأقل.');
  }

  const now = Date.now();
  let total = 0;

  for (const line of includedAllocLines) {
    const origAlloc = db
      .prepare(`SELECT amount_centimes FROM sdc_client_ledger_entries WHERE id = ?`)
      .get(line.allocation_entry_id) as { amount_centimes: number };
    const corrected = (
      db
        .prepare(`SELECT COALESCE(SUM(amount_centimes), 0) AS c FROM sdc_client_ledger_entries WHERE reverses_entry_id = ?`)
        .get(line.allocation_entry_id) as { c: number }
    ).c;
    const reserved = (
      db
        .prepare(
          `SELECT COALESCE(SUM(l.proposed_amount_centimes), 0) AS r
           FROM promoter_payment_batch_lines l
           INNER JOIN promoter_payment_batches b ON b.id = l.batch_id
           WHERE l.allocation_entry_id = ? AND b.status = 'Approved' AND l.decision = 'Included'`
        )
        .get(line.allocation_entry_id) as { r: number }
    ).r;
    const remaining = subCentimes(subCentimes(origAlloc.amount_centimes, corrected), reserved);
    if (line.proposed_amount_centimes > remaining) {
      throw new Error('تغيّر الرصيد المتاح لأحد التخصيصات؛ يرجى مراجعة المسودة أو إنشاء مسودة جديدة.');
    }
    db.prepare(
      `UPDATE promoter_payment_batch_lines
       SET corrected_at_approval_centimes = ?, reserved_at_approval_centimes = ?, available_at_approval_centimes = ?
       WHERE id = ?`
    ).run(corrected, reserved, remaining, line.id);
    total = addCentimes(total, line.proposed_amount_centimes);
  }

  for (const line of includedNetLines) {
    // Snapshot approval columns before setting batch status = 'Approved'
    db.prepare(
      `UPDATE promoter_payment_batch_deposit_net_lines
       SET reserved_at_approval_centimes = 0, available_at_approval_centimes = ?
       WHERE id = ?`
    ).run(line.net_amount_centimes, line.id);

    // Reserve the net settlement cheque inside deposit_settlement_cheque_batch_events (trigger checks batch.status = 'Draft')
    db.prepare(
      `INSERT INTO deposit_settlement_cheque_batch_events
       (id, cheque_id, treasury_account_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, promoter_payment_batch_id, promoter_payment_batch_line_id, promoter_payment_cheque_id, evidence_reference)
       VALUES (?, ?, ?, 1, 'ConsolidatedIntoPromoterBatch', ?, ?, ?, ?, NULL, NULL)`
    ).run(crypto.randomUUID(), line.settlement_cheque_id, batch.treasury_account_id, now, now, batch.id, line.id);

    total = addCentimes(total, line.proposed_amount_centimes);
  }

  if (total <= 0) {
    throw new Error('مجموع الدفعة المعتمدة يجب أن يكون موجباً.');
  }

  db.prepare(
    `UPDATE promoter_payment_batches SET total_amount_centimes = ?, status = 'Approved', approved_at_utc_unix_ms = ? WHERE id = ?`
  ).run(total, now, batch.id);
}

export function cancelPromoterDraftBatch(db: DatabaseSync, input: { batchId: string }): void {
  const batch = db.prepare(`SELECT id, status FROM promoter_payment_batches WHERE id = ?`).get(input.batchId) as
    | { id: string; status: string }
    | undefined;
  if (!batch) throw new Error('الدفعة غير موجودة.');
  if (batch.status !== 'Draft') {
    throw new Error('يمكن إلغاء المسودات (Draft) فقط؛ الدفعات المعتمدة ثابتة وغير قابلة للتعديل.');
  }
  db.prepare(`UPDATE promoter_payment_batches SET status = 'Cancelled' WHERE id = ?`).run(batch.id);
}

// ---------- Promoter Payment Cheque & Lifecycle & Report Snapshot ----------

export function issuePromoterCheque(
  db: DatabaseSync,
  input: { batchId: string; chequeNumber: string; chequeDate: string }
): string {
  const batch = db.prepare(`SELECT * FROM promoter_payment_batches WHERE id = ?`).get(input.batchId) as
    | { id: string; promoter_party_id: string; treasury_account_id: string; status: string; total_amount_centimes: number }
    | undefined;
  if (!batch) throw new Error('الدفعة غير موجودة.');
  if (batch.status !== 'Approved') {
    throw new Error('لا يمكن إصدار شيك مرقٍ إلا بعد اعتماد الدفعة (Approved).');
  }
  const existingCheque = db.prepare(`SELECT id FROM promoter_payment_cheques WHERE batch_id = ?`).get(batch.id);
  if (existingCheque) {
    throw new Error('تم إصدار شيك لهذه الدفعة مسبقاً؛ لا يجوز إصدار أكثر من شيك واحد لنفس الدفعة.');
  }
  const chequeNumber = cleanRequiredText(input.chequeNumber, 40, 'رقم الشيك');
  const chequeDate = validateIsoDate(input.chequeDate, 'تاريخ الشيك');
  const dupNumber = db
    .prepare(`SELECT id FROM promoter_payment_cheques WHERE treasury_account_id = ? AND cheque_number = ?`)
    .get(batch.treasury_account_id, chequeNumber);
  if (dupNumber) {
    throw new Error('يوجد بالفعل شيك مرقٍ بنفس الرقم في حساب SDC.');
  }

  const now = Date.now();
  const chequeId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO promoter_payment_cheques (id, batch_id, treasury_account_id, payee_party_id, cheque_number, cheque_date, amount_centimes, issued_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(chequeId, batch.id, batch.treasury_account_id, batch.promoter_party_id, chequeNumber, chequeDate, batch.total_amount_centimes, now);

  db.prepare(
    `INSERT INTO promoter_payment_cheque_events (id, cheque_id, treasury_account_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, evidence_reference, notes, treasury_ledger_entry_id)
     VALUES (?, ?, ?, 1, 'Issued', ?, ?, NULL, NULL, NULL)`
  ).run(crypto.randomUUID(), chequeId, batch.treasury_account_id, now, now);

  return chequeId;
}

export function recordPromoterChequeEvent(
  db: DatabaseSync,
  input: {
    chequeId: string;
    eventType: Exclude<ChequeLifecycleEventType, 'Issued'>;
    evidenceReference?: string | null;
    notes?: string | null;
    treasuryLedgerEntryId?: string | null;
  }
): string {
  const cheque = db
    .prepare(`SELECT * FROM promoter_payment_cheques WHERE id = ?`)
    .get(input.chequeId) as
    | { id: string; batch_id: string; treasury_account_id: string; amount_centimes: number }
    | undefined;
  if (!cheque) throw new Error('شيك المرقي غير موجود.');

  const events = db
    .prepare(`SELECT sequence, event_type FROM promoter_payment_cheque_events WHERE cheque_id = ? ORDER BY sequence ASC`)
    .all(cheque.id) as Array<{ sequence: number; event_type: ChequeLifecycleEventType }>;
  const last = events[events.length - 1];
  const currentState = last ? last.event_type : 'Issued';
  const nextSeq = (last?.sequence ?? 0) + 1;

  const allowed: Record<ChequeLifecycleEventType, ChequeLifecycleEventType[]> = {
    Issued: ['Delivered', 'Returned', 'Rejected', 'Cancelled'],
    Delivered: ['Cleared', 'Returned', 'Rejected'],
    Cleared: [],
    Returned: [],
    Rejected: [],
    Cancelled: [],
  };
  if (!allowed[currentState].includes(input.eventType)) {
    throw new Error(`انتقال غير مسموح من '${currentState}' إلى '${input.eventType}'.`);
  }

  let evidenceRef: string | null = null;
  let notes = cleanOptionalText(input.notes, 300, 'الملاحظات');
  let ledgerEntryId: string | null = null;

  if (input.eventType === 'Delivered') {
    evidenceRef = cleanRequiredText(input.evidenceReference, 160, 'مرجع إثبات التسليم');
  } else if (input.eventType === 'Cleared') {
    evidenceRef = cleanRequiredText(input.evidenceReference, 160, 'مرجع إثبات الصرف البنكي');
    if (!input.treasuryLedgerEntryId) {
      throw new Error('تأكيد صرف شيك المرقي يتطلب ربطه بقيد صرف SDC مرحّل مطابق لمبلغ الشيك.');
    }
    const ledger = db
      .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, status FROM ledger_entries WHERE id = ?`)
      .get(input.treasuryLedgerEntryId) as
      | { id: string; treasury_account_id: string; direction: string; amount_centimes: number; status: string }
      | undefined;
    if (
      !ledger ||
      ledger.treasury_account_id !== SDC_ACCOUNT_ID ||
      ledger.status !== 'Posted' ||
      ledger.direction !== 'Disbursement' ||
      ledger.amount_centimes !== cheque.amount_centimes
    ) {
      throw new Error('قيد الصرف يجب أن يكون قيد صرف مرحّلاً (Posted Disbursement) في حساب SDC وبنفس مبلغ الشيك تماماً.');
    }
    const usedElsewhere = db
      .prepare(`SELECT 1 FROM promoter_payment_cheque_events WHERE treasury_ledger_entry_id = ?`)
      .get(ledger.id);
    if (usedElsewhere) {
      throw new Error('قيد الصرف هذا مستخدم مسبقاً لتصفية شيك آخر.');
    }
    ledgerEntryId = ledger.id;
  } else {
    notes = cleanRequiredText(input.notes, 300, 'سبب الإرجاع أو الرفض أو الإلغاء');
  }

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO promoter_payment_cheque_events (id, cheque_id, treasury_account_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, evidence_reference, notes, treasury_ledger_entry_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(id, cheque.id, cheque.treasury_account_id, nextSeq, input.eventType, now, now, evidenceRef, notes, ledgerEntryId);

  // If Cleared: automatically append PaidThroughPromoterBatch on all included DepositNet lines and settle deposits
  if (input.eventType === 'Cleared' && evidenceRef) {
    const netLines = db
      .prepare(`SELECT * FROM promoter_payment_batch_deposit_net_lines WHERE batch_id = ? AND decision = 'Included'`)
      .all(cheque.batch_id) as Array<{ id: string; deposit_id: string; settlement_cheque_id: string }>;
    for (const nl of netLines) {
      db.prepare(
        `INSERT INTO deposit_settlement_cheque_batch_events
         (id, cheque_id, treasury_account_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, promoter_payment_batch_id, promoter_payment_batch_line_id, promoter_payment_cheque_id, evidence_reference)
         VALUES (?, ?, ?, 2, 'PaidThroughPromoterBatch', ?, ?, ?, ?, ?, ?)`
      ).run(crypto.randomUUID(), nl.settlement_cheque_id, cheque.treasury_account_id, now, now, cheque.batch_id, nl.id, cheque.id, evidenceRef);

      const st = db.prepare(`SELECT id FROM deposit_settlements WHERE deposit_id = ?`).get(nl.deposit_id) as { id: string } | undefined;
      if (st) {
        refreshDepositSettlementCompletion(db, st.id, nl.deposit_id);
      }
    }
  }

  return id;
}

export function getPromoterReportSnapshot(db: DatabaseSync, batchId: string): PromoterReportSnapshotDto {
  const snap = getWorkspaceSnapshot(db);
  const batch = snap.promoterBatches.find((b) => b.id === batchId);
  if (!batch) throw new Error('الدفعة غير موجودة.');
  if (batch.status !== 'Approved' || !batch.approvedAtUtcUnixMs) {
    throw new Error('يمكن طباعة الكشف المعتمد فقط للدفعات المعتمدة (Approved).');
  }
  if (!batch.cheque) {
    throw new Error('يجب إصدار شيك المرقي أولاً قبل طباعة الكشف التفصيلي المعتمد.');
  }
  const includedLines = batch.lines.filter((l) => l.decision === 'Included');
  if (includedLines.length === 0) {
    throw new Error('لا توجد أسطر مضمّنة في الدفعة.');
  }
  const includedSum = includedLines.reduce((acc, l) => addCentimes(acc, l.proposedAmountCentimes), 0);
  if (includedSum !== batch.totalAmountCentimes || batch.cheque.amountCentimes !== batch.totalAmountCentimes) {
    throw new Error('خلل في التطابق: مجموع الأسطر المضمّنة لا يساوي إجمالي الدفعة أو مبلغ الشيك.');
  }

  return {
    batchId: batch.id,
    promoterName: batch.promoterName,
    treasuryAccountName: 'حساب الزبائن (SDC)',
    periodStart: batch.periodStart,
    periodEnd: batch.periodEnd,
    approvedAtUtcUnixMs: batch.approvedAtUtcUnixMs,
    chequeNumber: batch.cheque.chequeNumber,
    chequeDate: batch.cheque.chequeDate,
    chequeStatus: batch.cheque.currentStatus,
    totalAmountCentimes: batch.totalAmountCentimes,
    includedLineCount: includedLines.length,
    includedLines,
  };
}
