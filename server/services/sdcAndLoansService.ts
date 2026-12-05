import crypto from 'node:crypto';
import type { DatabaseSync } from 'node:sqlite';
import { addCentimes, parseMoneyCentimes, subCentimes, formatDzd } from '../money.js';
import { SDC_ACCOUNT_ID } from '../schema.js';
import { cleanOptionalText, cleanRequiredText, validateIsoDate } from './coreService.js';
import type { LoanChequeEventType, PartyFileRoleType } from '../types.js';

function ensurePartyFileRole(db: DatabaseSync, partyId: string, officeFileId: string, role: PartyFileRoleType, nowMs: number): void {
  const exists = db
    .prepare(`SELECT 1 FROM party_file_roles WHERE party_id = ? AND office_file_id = ? AND role = ?`)
    .get(partyId, officeFileId, role);
  if (!exists) {
    db.prepare(`INSERT INTO party_file_roles (id, party_id, office_file_id, role, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, ?)`).run(
      crypto.randomUUID(),
      partyId,
      officeFileId,
      role,
      nowMs
    );
  }
}

function getSourceDistributedCentimes(db: DatabaseSync, sourceId: string, sourceDirection: 'Receipt' | 'Disbursement'): number {
  const rows = db
    .prepare(`SELECT direction, amount_centimes FROM sdc_client_ledger_entries WHERE source_ledger_entry_id = ?`)
    .all(sourceId) as Array<{ direction: 'Receipt' | 'Disbursement'; amount_centimes: number }>;
  let total = 0;
  for (const r of rows) {
    total = r.direction === sourceDirection ? addCentimes(total, r.amount_centimes) : subCentimes(total, r.amount_centimes);
  }
  return total;
}

function getSourceActiveHeldCentimes(db: DatabaseSync, sourceId: string): number {
  const holds = db
    .prepare(`SELECT id, amount_centimes FROM sdc_allocation_holds WHERE source_ledger_entry_id = ?`)
    .all(sourceId) as Array<{ id: string; amount_centimes: number }>;
  let total = 0;
  for (const h of holds) {
    const rel = db
      .prepare(`SELECT COALESCE(SUM(amount_centimes), 0) AS released FROM sdc_allocation_hold_releases WHERE hold_id = ?`)
      .get(h.id) as { released: number };
    const rem = subCentimes(h.amount_centimes, rel.released);
    if (rem > 0) total = addCentimes(total, rem);
  }
  return total;
}

function assertSourceReceiptAvailable(db: DatabaseSync, sourceId: string): {
  id: string;
  direction: 'Receipt' | 'Disbursement';
  amountCentimes: number;
  occurredOn: string;
  availableCentimes: number;
} {
  const src = db
    .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, occurred_on, status FROM ledger_entries WHERE id = ?`)
    .get(sourceId) as
    | {
        id: string;
        treasury_account_id: string;
        direction: 'Receipt' | 'Disbursement';
        amount_centimes: number;
        occurred_on: string;
        status: string;
      }
    | undefined;

  if (!src || src.treasury_account_id !== SDC_ACCOUNT_ID) {
    throw new Error('القيد المصدري غير موجود في حساب الزبائن (SDC).');
  }
  if (src.status !== 'Posted') {
    throw new Error('يمكن توزيع أو حجز الحركات المرحّلة المثبتة (Posted) فقط في حساب الزبائن.');
  }
  const linkedDeposit = db
    .prepare(`SELECT reference FROM office_deposits WHERE source_ledger_entry_id = ?`)
    .get(sourceId) as { reference: string } | undefined;
  if (linkedDeposit) {
    throw new Error(`قيد القبض مرتبط بوديعة مكتب (${linkedDeposit.reference}) ولا يمكن تخصيصه لزبون أو تجميده.`);
  }

  const distributed = getSourceDistributedCentimes(db, sourceId, src.direction);
  const held = src.direction === 'Receipt' ? getSourceActiveHeldCentimes(db, sourceId) : 0;
  const available = subCentimes(subCentimes(src.amount_centimes, distributed), held);
  return {
    id: src.id,
    direction: src.direction,
    amountCentimes: src.amount_centimes,
    occurredOn: src.occurred_on,
    availableCentimes: available,
  };
}

// ---------- Holds & Releases ----------

export function createAllocationHold(
  db: DatabaseSync,
  input: { sourceLedgerEntryId: string; amount: string | number; reason: string }
): string {
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ الحجز' });
  const reason = cleanRequiredText(input.reason, 300, 'سبب الحجز');
  const src = assertSourceReceiptAvailable(db, input.sourceLedgerEntryId);
  if (src.direction !== 'Receipt') {
    throw new Error('يمكن تطبيق الحجز فقط على قيود قبض SDC المرحّلة.');
  }
  if (amountCentimes > src.availableCentimes) {
    throw new Error(`مبلغ الحجز يتجاوز الرصيد المتاح غير الموزع (${formatDzd(Math.max(0, src.availableCentimes))} دج).`);
  }
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO sdc_allocation_holds (id, treasury_account_id, source_ledger_entry_id, amount_centimes, reason, created_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?)`
  ).run(id, SDC_ACCOUNT_ID, src.id, amountCentimes, reason, Date.now());
  return id;
}

export function releaseAllocationHold(
  db: DatabaseSync,
  input: { holdId: string; amount: string | number; reason: string }
): string {
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ رفع الحجز' });
  const reason = cleanRequiredText(input.reason, 300, 'سبب رفع الحجز');
  const hold = db
    .prepare(`SELECT id, treasury_account_id, amount_centimes FROM sdc_allocation_holds WHERE id = ?`)
    .get(input.holdId) as { id: string; treasury_account_id: string; amount_centimes: number } | undefined;
  if (!hold || hold.treasury_account_id !== SDC_ACCOUNT_ID) {
    throw new Error('الحجز غير موجود في حساب SDC.');
  }
  const rel = db
    .prepare(`SELECT COALESCE(SUM(amount_centimes), 0) AS released FROM sdc_allocation_hold_releases WHERE hold_id = ?`)
    .get(hold.id) as { released: number };
  const remaining = subCentimes(hold.amount_centimes, rel.released);
  if (amountCentimes > remaining) {
    throw new Error(`مبلغ الرفع يتجاوز المتبقي المحجوز (${formatDzd(Math.max(0, remaining))} دج).`);
  }
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO sdc_allocation_hold_releases (id, hold_id, amount_centimes, reason, released_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?)`
  ).run(id, hold.id, amountCentimes, reason, Date.now());
  return id;
}

// ---------- SDC Client Subledger ----------

export function recordSdcClientAllocationOrPayment(
  db: DatabaseSync,
  input: {
    entryType: 'Allocation' | 'Payment';
    partyId: string;
    sourceLedgerEntryId: string;
    amount: string | number;
    occurredOn: string;
    reference?: string | null;
    notes?: string | null;
    officeFileId?: string | null;
    promoterPartyId?: string | null;
    rightsHolderPartyId?: string | null;
    projectReference?: string | null;
    propertyUnitReference?: string | null;
  }
): string {
  const party = db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.partyId);
  if (!party) throw new Error('الطرف/الزبون غير موجود.');
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ الحركة' });
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ الحركة');
  const reference = cleanOptionalText(input.reference, 120, 'المرجع');
  const notes = cleanOptionalText(input.notes, 500, 'الملاحظات');
  const projectRef = cleanOptionalText(input.projectReference, 80, 'مرجع المشروع');
  const unitRef = cleanOptionalText(input.propertyUnitReference, 80, 'مرجع الوحدة العقارية');

  const expectedDirection = input.entryType === 'Allocation' ? 'Receipt' : 'Disbursement';
  const src = assertSourceReceiptAvailable(db, input.sourceLedgerEntryId);
  if (src.direction !== expectedDirection) {
    throw new Error(
      input.entryType === 'Allocation'
        ? 'التخصيص للزبون يتطلب قيد قبض (Receipt) مرحّلاً في حساب SDC.'
        : 'صرف الزبون يتطلب قيد صرف (Disbursement) مرحّلاً في حساب SDC.'
    );
  }
  if (amountCentimes > src.availableCentimes) {
    throw new Error(`المبلغ المطلوب يتجاوز الرصيد المتاح في المصدر (${formatDzd(Math.max(0, src.availableCentimes))} دج).`);
  }

  if (input.entryType === 'Payment') {
    const clientEntries = db
      .prepare(`SELECT direction, amount_centimes FROM sdc_client_ledger_entries WHERE party_id = ?`)
      .all(input.partyId) as Array<{ direction: 'Receipt' | 'Disbursement'; amount_centimes: number }>;
    let bal = 0;
    for (const ce of clientEntries) {
      bal = ce.direction === 'Receipt' ? addCentimes(bal, ce.amount_centimes) : subCentimes(bal, ce.amount_centimes);
    }
    if (amountCentimes > bal) {
      throw new Error(`رصيد الزبون الحالي (${formatDzd(bal)} دج) لا يكفي لتغطية هذا الصرف.`);
    }
  }

  if (input.officeFileId && !db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId)) {
    throw new Error('الملف المرجعي غير موجود.');
  }
  if (input.promoterPartyId && !db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.promoterPartyId)) {
    throw new Error('طرف المرقي غير موجود.');
  }
  if (input.rightsHolderPartyId && !db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.rightsHolderPartyId)) {
    throw new Error('صاحب الحق غير موجود.');
  }

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO sdc_client_ledger_entries (id, party_id, treasury_account_id, source_ledger_entry_id, entry_type, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, reference, notes, reverses_entry_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL)`
  ).run(id, input.partyId, SDC_ACCOUNT_ID, src.id, input.entryType, expectedDirection, amountCentimes, occurredOn, now, reference, notes);

  if (input.officeFileId || input.promoterPartyId || input.rightsHolderPartyId || projectRef || unitRef) {
    db.prepare(
      `INSERT INTO sdc_client_ledger_contexts (ledger_entry_id, office_file_id, promoter_party_id, rights_holder_party_id, project_reference, property_unit_reference)
       VALUES (?, ?, ?, ?, ?, ?)`
    ).run(id, input.officeFileId || null, input.promoterPartyId || null, input.rightsHolderPartyId || null, projectRef, unitRef);
  }

  if (input.officeFileId) {
    ensurePartyFileRole(db, input.partyId, input.officeFileId, 'Client', now);
    if (input.promoterPartyId) ensurePartyFileRole(db, input.promoterPartyId, input.officeFileId, 'Promoter', now);
    if (input.rightsHolderPartyId) ensurePartyFileRole(db, input.rightsHolderPartyId, input.officeFileId, 'RightsHolder', now);
  }

  return id;
}

export function reverseSdcClientEntry(
  db: DatabaseSync,
  input: { originalEntryId: string; occurredOn: string; notes: string; amount?: string | number | null }
): string {
  const notes = cleanRequiredText(input.notes, 500, 'سبب التصحيح/العكس');
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ التصحيح');
  const orig = db
    .prepare(`SELECT * FROM sdc_client_ledger_entries WHERE id = ?`)
    .get(input.originalEntryId) as
    | {
        id: string;
        party_id: string;
        treasury_account_id: string;
        source_ledger_entry_id: string;
        entry_type: 'Allocation' | 'Payment' | 'Correction';
        direction: 'Receipt' | 'Disbursement';
        amount_centimes: number;
      }
    | undefined;
  if (!orig) throw new Error('حركة الزبون الأصلية غير موجودة.');
  if (orig.entry_type === 'Correction') {
    throw new Error('لا يمكن عكس قيد تصحيح (Correction) مرة أخرى.');
  }

  const alreadyReversed = (
    db
      .prepare(`SELECT COALESCE(SUM(amount_centimes), 0) AS total FROM sdc_client_ledger_entries WHERE reverses_entry_id = ?`)
      .get(orig.id) as { total: number }
  ).total;
  let maxReversible = subCentimes(orig.amount_centimes, alreadyReversed);

  if (orig.entry_type === 'Allocation') {
    const reserved = (
      db
        .prepare(
          `SELECT COALESCE(SUM(l.proposed_amount_centimes), 0) AS reserved
           FROM promoter_payment_batch_lines l
           INNER JOIN promoter_payment_batches b ON b.id = l.batch_id
           WHERE l.allocation_entry_id = ? AND b.status = 'Approved' AND l.decision = 'Included'`
        )
        .get(orig.id) as { reserved: number }
    ).reserved;
    maxReversible = subCentimes(maxReversible, reserved);
  }

  if (maxReversible <= 0) {
    throw new Error('تم عكس هذا القيد بالكامل أو تم حجزه ضمن دفعة مرقٍ معتمدة.');
  }

  const amountCentimes =
    input.amount != null && String(input.amount).trim().length > 0
      ? parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ التصحيح' })
      : maxReversible;

  if (amountCentimes > maxReversible) {
    throw new Error(`مبلغ التصحيح يتجاوز الرصيد القابل للعكس (${formatDzd(maxReversible)} دج).`);
  }

  const reverseDirection = orig.direction === 'Receipt' ? 'Disbursement' : 'Receipt';
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO sdc_client_ledger_entries (id, party_id, treasury_account_id, source_ledger_entry_id, entry_type, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, reference, notes, reverses_entry_id)
     VALUES (?, ?, ?, ?, 'Correction', ?, ?, ?, ?, NULL, ?, ?)`
  ).run(id, orig.party_id, orig.treasury_account_id, orig.source_ledger_entry_id, reverseDirection, amountCentimes, occurredOn, Date.now(), notes, orig.id);

  return id;
}

// ---------- Incoming Bank Loan Cheques ----------

export function registerIncomingLoanCheque(
  db: DatabaseSync,
  input: {
    bankPartyId: string;
    chequeNumber: string;
    chequeDate: string;
    approvedLoanAmount: string | number;
    releasedLoanAmount: string | number;
    chequeAmount: string | number;
    borrowerPartyId: string;
    officeFileId: string;
    promoterPartyId?: string | null;
    loanReference: string;
    projectReference?: string | null;
    propertyUnitReference?: string | null;
    notes?: string | null;
  }
): string {
  if (!db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.bankPartyId)) throw new Error('طرف البنك غير موجود.');
  if (!db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.borrowerPartyId)) throw new Error('طرف المقترض غير موجود.');
  if (!db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId)) throw new Error('الملف غير موجود.');
  if (input.promoterPartyId && !db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.promoterPartyId)) {
    throw new Error('طرف المرقي غير موجود.');
  }

  const chequeNumber = cleanRequiredText(input.chequeNumber, 40, 'رقم الشيك');
  const chequeDate = validateIsoDate(input.chequeDate, 'تاريخ الشيك');
  const loanReference = cleanRequiredText(input.loanReference, 120, 'مرجع القرض');
  const projectReference = cleanOptionalText(input.projectReference, 80, 'مرجع المشروع');
  const propertyUnitReference = cleanOptionalText(input.propertyUnitReference, 80, 'مرجع الوحدة');
  const notes = cleanOptionalText(input.notes, 300, 'ملاحظات الاستلام');

  const approved = parseMoneyCentimes(input.approvedLoanAmount, { fieldLabel: 'مبلغ القرض المعتمد' });
  const released = parseMoneyCentimes(input.releasedLoanAmount, { fieldLabel: 'المبلغ المفرج عنه' });
  const chequeAmount = parseMoneyCentimes(input.chequeAmount, { fieldLabel: 'مبلغ الشيك' });

  if (released > approved) {
    throw new Error('المبلغ المفرج عنه من القرض لا يمكن أن يتجاوز مبلغ القرض المعتمد.');
  }
  if (chequeAmount > released) {
    throw new Error('مبلغ الشيك الوارد لا يمكن أن يتجاوز المبلغ المفرج عنه من القرض.');
  }

  const dup = db
    .prepare(`SELECT id FROM incoming_loan_cheques WHERE bank_party_id = ? AND cheque_number = ?`)
    .get(input.bankPartyId, chequeNumber);
  if (dup) {
    throw new Error('يوجد شيك قرض مسجل بنفس الرقم لدى نفس البنك.');
  }

  const now = Date.now();
  const chequeId = crypto.randomUUID();
  db.prepare(
    `INSERT INTO incoming_loan_cheques (id, bank_party_id, cheque_number, cheque_date, approved_loan_amount_centimes, released_loan_amount_centimes, cheque_amount_centimes, borrower_party_id, office_file_id, promoter_party_id, loan_reference, project_reference, property_unit_reference, received_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(
    chequeId,
    input.bankPartyId,
    chequeNumber,
    chequeDate,
    approved,
    released,
    chequeAmount,
    input.borrowerPartyId,
    input.officeFileId,
    input.promoterPartyId || null,
    loanReference,
    projectReference,
    propertyUnitReference,
    now
  );

  db.prepare(
    `INSERT INTO incoming_loan_cheque_events (id, cheque_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, reference, notes, sdc_ledger_entry_id, treasury_account_id)
     VALUES (?, ?, 1, 'Received', ?, ?, ?, ?, NULL, NULL)`
  ).run(crypto.randomUUID(), chequeId, now, now, loanReference, notes);

  ensurePartyFileRole(db, input.bankPartyId, input.officeFileId, 'Bank', now);
  ensurePartyFileRole(db, input.borrowerPartyId, input.officeFileId, 'Client', now);
  if (input.promoterPartyId) ensurePartyFileRole(db, input.promoterPartyId, input.officeFileId, 'Promoter', now);

  return chequeId;
}

export function recordIncomingLoanChequeEvent(
  db: DatabaseSync,
  input: {
    chequeId: string;
    eventType: Exclude<LoanChequeEventType, 'Received'>;
    reference?: string | null;
    notes?: string | null;
    sdcLedgerEntryId?: string | null;
  }
): string {
  const cheque = db
    .prepare(`SELECT id, cheque_amount_centimes FROM incoming_loan_cheques WHERE id = ?`)
    .get(input.chequeId) as { id: string; cheque_amount_centimes: number } | undefined;
  if (!cheque) throw new Error('شيك القرض غير موجود.');

  const events = db
    .prepare(`SELECT sequence, event_type FROM incoming_loan_cheque_events WHERE cheque_id = ? ORDER BY sequence ASC`)
    .all(cheque.id) as Array<{ sequence: number; event_type: LoanChequeEventType }>;
  const last = events[events.length - 1];
  const currentState = last ? last.event_type : 'Received';
  const nextSeq = (last?.sequence ?? 0) + 1;

  const allowed: Record<LoanChequeEventType, LoanChequeEventType[]> = {
    Received: ['Deposited', 'Cancelled'],
    Deposited: ['PendingCollection', 'Collected', 'Returned', 'Rejected'],
    PendingCollection: ['Collected', 'Returned', 'Rejected'],
    Collected: [],
    Returned: [],
    Rejected: [],
    Cancelled: [],
  };

  if (!allowed[currentState].includes(input.eventType)) {
    throw new Error(`لا يمكن الانتقال من حالة '${currentState}' إلى '${input.eventType}'.`);
  }

  const reference = cleanOptionalText(input.reference, 120, 'المرجع');
  const notes = cleanOptionalText(input.notes, 300, 'الملاحظات');
  let sdcEntryId: string | null = null;
  let treasuryAccountId: string | null = null;

  if (input.eventType === 'Collected') {
    if (!input.sdcLedgerEntryId) {
      throw new Error('تأكيد تحصيل شيك القرض يتطلب ربطه بقيد قبض SDC مرحّل مطابق.');
    }
    const ledger = db
      .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, status FROM ledger_entries WHERE id = ?`)
      .get(input.sdcLedgerEntryId) as
      | { id: string; treasury_account_id: string; direction: string; amount_centimes: number; status: string }
      | undefined;
    if (!ledger || ledger.treasury_account_id !== SDC_ACCOUNT_ID || ledger.status !== 'Posted' || ledger.direction !== 'Receipt') {
      throw new Error('القيد المختار لتحصيل الشيك يجب أن يكون قيد قبض مرحّلاً (Posted) في حساب SDC.');
    }
    if (ledger.amount_centimes !== cheque.cheque_amount_centimes) {
      throw new Error(
        `مبلغ قيد القبض (${formatDzd(ledger.amount_centimes)} دج) لا يطابق مبلغ الشيك (${formatDzd(cheque.cheque_amount_centimes)} دج).`
      );
    }
    const alreadyLinked = db
      .prepare(`SELECT cheque_id FROM incoming_loan_cheque_events WHERE sdc_ledger_entry_id = ?`)
      .get(ledger.id);
    if (alreadyLinked) {
      throw new Error('قيد القبض هذا مرتبط مسبقاً بتحصيل شيك قرض آخر.');
    }
    const usedForDeposit = db
      .prepare(`SELECT id FROM office_deposits WHERE source_ledger_entry_id = ?`)
      .get(ledger.id);
    if (usedForDeposit) {
      throw new Error('قيد القبض مرتبط بوديعة مكتب ولا يمكن ربطه بتحصيل شيك قرض.');
    }
    sdcEntryId = ledger.id;
    treasuryAccountId = SDC_ACCOUNT_ID;
  } else if (['Returned', 'Rejected', 'Cancelled'].includes(input.eventType) && !notes) {
    throw new Error('يلزم إدخال ملاحظة أو سبب عند الإرجاع أو الرفض أو الإلغاء.');
  }

  const now = Date.now();
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO incoming_loan_cheque_events (id, cheque_id, sequence, event_type, occurred_at_utc_unix_ms, recorded_at_utc_unix_ms, reference, notes, sdc_ledger_entry_id, treasury_account_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(id, cheque.id, nextSeq, input.eventType, now, now, reference, notes, sdcEntryId, treasuryAccountId);

  return id;
}
