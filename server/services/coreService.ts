import crypto from 'node:crypto';
import type { DatabaseSync } from 'node:sqlite';
import { addCentimes, parseMoneyCentimes, subCentimes } from '../money.js';
import { OPN_ACCOUNT_ID, SDC_ACCOUNT_ID } from '../schema.js';
import type {
  AccountCode,
  CashMovementDto,
  ClientBalanceSummaryDto,
  DepositSettlementChequeDto,
  IncomingLoanChequeDto,
  LedgerDirection,
  LedgerEntryDto,
  LegacyPartyRole,
  OfficeDepositDto,
  OfficeFileDto,
  OfficePartyDto,
  PartyDto,
  PartyFileRoleDto,
  PartyFileRoleType,
  PartyType,
  PaymentMethod,
  FundPool,
  PromoterBatchDto,
  PromoterBatchLineDto,
  PromoterPaymentChequeDto,
  SdcAllocationHoldDto,
  SdcClientLedgerEntryDto,
  SdcSourceReceiptDto,
  TreasuryAccountDto,
  TreasuryStatementDto,
  WorkspaceSnapshotDto,
} from '../types.js';

export function validateIsoDate(raw: string | undefined | null, label = 'التاريخ'): string {
  if (typeof raw !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(raw.trim())) {
    throw new Error(`${label} غير صالح؛ الصيغة المطلوبة YYYY-MM-DD.`);
  }
  const val = raw.trim();
  const d = new Date(`${val}T00:00:00Z`);
  if (Number.isNaN(d.getTime()) || d.toISOString().slice(0, 10) !== val) {
    throw new Error(`${label} غير صالح.`);
  }
  return val;
}

export function cleanOptionalText(raw: string | null | undefined, maxLen = 300, label = 'النص'): string | null {
  if (raw == null) return null;
  const trimmed = raw.trim();
  if (trimmed.length === 0) return null;
  if (trimmed.length > maxLen) {
    throw new Error(`${label} يتجاوز الحد الأقصى (${maxLen} محرفاً).`);
  }
  if (/[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]/.test(trimmed)) {
    throw new Error(`${label} يحتوي على محارف تحكم غير مسموح بها.`);
  }
  return trimmed;
}

export function cleanRequiredText(raw: string | null | undefined, maxLen = 160, label = 'الحقل'): string {
  const val = cleanOptionalText(raw, maxLen, label);
  if (!val) {
    throw new Error(`${label} مطلوب ولا يمكن تركه فارغاً.`);
  }
  return val;
}

export function getAccountIdByCode(code: AccountCode): string {
  if (code === 'OPN') return OPN_ACCOUNT_ID;
  if (code === 'SDC') return SDC_ACCOUNT_ID;
  throw new Error('رمز حساب الخزينة يجب أن يكون OPN أو SDC.');
}

// ---------- Ledger Entries (OPN & SDC) ----------

export function registerLedgerEntry(
  db: DatabaseSync,
  input: {
    accountCode: AccountCode;
    direction: LedgerDirection;
    amount: string | number;
    occurredOn: string;
    reference?: string | null;
    notes?: string | null;
  }
): string {
  const accountId = getAccountIdByCode(input.accountCode);
  if (input.direction !== 'Receipt' && input.direction !== 'Disbursement') {
    throw new Error('اتجاه الحركة غير صالح.');
  }
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ الحركة' });
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ الحركة');
  const reference = cleanOptionalText(input.reference, 120, 'المرجع');
  const notes = cleanOptionalText(input.notes, 500, 'الملاحظات');
  const id = crypto.randomUUID();
  const now = Date.now();

  db.prepare(
    `INSERT INTO ledger_entries (id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, status, reference, evidence_reference, notes, posted_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, 'PendingEvidence', ?, NULL, ?, NULL)`
  ).run(id, accountId, input.direction, amountCentimes, occurredOn, now, reference, notes);

  return id;
}

export function postLedgerEntry(
  db: DatabaseSync,
  input: { entryId: string; evidenceReference: string }
): void {
  const evidence = cleanRequiredText(input.evidenceReference, 160, 'مرجع الإثبات');
  const entry = db
    .prepare(`SELECT id, status FROM ledger_entries WHERE id = ?`)
    .get(input.entryId) as { id: string; status: string } | undefined;
  if (!entry) {
    throw new Error('الحركة المحاسبية غير موجودة.');
  }
  if (entry.status !== 'PendingEvidence') {
    throw new Error('تم ترحيل هذه الحركة مسبقاً.');
  }
  const now = Date.now();
  db.prepare(
    `UPDATE ledger_entries SET status = 'Posted', evidence_reference = ?, posted_at_utc_unix_ms = ? WHERE id = ?`
  ).run(evidence, now, input.entryId);
}

// ---------- Treasury Reconciliation ----------

export function createTreasuryStatement(
  db: DatabaseSync,
  input: {
    accountCode: AccountCode;
    reference: string;
    periodStart: string;
    periodEnd: string;
    openingBalance: string | number;
    closingBalance: string | number;
  }
): string {
  const accountId = getAccountIdByCode(input.accountCode);
  const reference = cleanRequiredText(input.reference, 120, 'مرجع الكشف');
  const periodStart = validateIsoDate(input.periodStart, 'بداية الفترة');
  const periodEnd = validateIsoDate(input.periodEnd, 'نهاية الفترة');
  if (periodEnd < periodStart) {
    throw new Error('تاريخ نهاية الفترة يجب أن يكون بعد أو يساوي تاريخ البداية.');
  }
  const openingCentimes = parseMoneyCentimes(input.openingBalance, {
    allowZero: true,
    allowNegative: true,
    fieldLabel: 'الرصيد الافتتاحي',
  });
  const closingCentimes = parseMoneyCentimes(input.closingBalance, {
    allowZero: true,
    allowNegative: true,
    fieldLabel: 'الرصيد الختامي',
  });

  const existingPeriod = db
    .prepare(`SELECT id FROM treasury_statements WHERE treasury_account_id = ? AND period_start = ? AND period_end = ?`)
    .get(accountId, periodStart, periodEnd);
  if (existingPeriod) {
    throw new Error('يوجد بالفعل كشف خزينة مسجل لنفس الحساب ونفس الفترة.');
  }

  const existingRef = db
    .prepare(`SELECT id FROM treasury_statements WHERE treasury_account_id = ? AND reference = ?`)
    .get(accountId, reference);
  if (existingRef) {
    throw new Error('يوجد بالفعل كشف خزينة بنفس المرجع لهذا الحساب.');
  }

  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO treasury_statements (id, treasury_account_id, reference, period_start, period_end, opening_balance_centimes, closing_balance_centimes, recorded_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?)`
  ).run(id, accountId, reference, periodStart, periodEnd, openingCentimes, closingCentimes, Date.now());
  return id;
}

export function addStatementLine(
  db: DatabaseSync,
  input: {
    statementId: string;
    direction: LedgerDirection;
    amount: string | number;
    occurredOn: string;
    reference?: string | null;
    description?: string | null;
  }
): string {
  const statement = db
    .prepare(`SELECT id, treasury_account_id, period_start, period_end FROM treasury_statements WHERE id = ?`)
    .get(input.statementId) as
    | { id: string; treasury_account_id: string; period_start: string; period_end: string }
    | undefined;
  if (!statement) {
    throw new Error('كشف الخزينة غير موجود.');
  }
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ سطر الكشف');
  if (occurredOn < statement.period_start || occurredOn > statement.period_end) {
    throw new Error('تاريخ سطر الكشف يجب أن يقع ضمن فترة الكشف المحددة.');
  }
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'مبلغ السطر' });
  const reference = cleanOptionalText(input.reference, 120, 'المرجع');
  const description = cleanOptionalText(input.description, 300, 'الوصف');
  const id = crypto.randomUUID();

  db.prepare(
    `INSERT INTO treasury_statement_lines (id, statement_id, treasury_account_id, direction, amount_centimes, occurred_on, reference, description, matched_ledger_entry_id)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, NULL)`
  ).run(id, statement.id, statement.treasury_account_id, input.direction, amountCentimes, occurredOn, reference, description);
  return id;
}

export function matchStatementLine(
  db: DatabaseSync,
  input: { statementLineId: string; ledgerEntryId: string }
): void {
  const line = db
    .prepare(
      `SELECT l.id, l.statement_id, l.treasury_account_id, l.direction, l.amount_centimes, l.matched_ledger_entry_id, s.period_start, s.period_end
       FROM treasury_statement_lines l
       INNER JOIN treasury_statements s ON s.id = l.statement_id
       WHERE l.id = ?`
    )
    .get(input.statementLineId) as
    | {
        id: string;
        statement_id: string;
        treasury_account_id: string;
        direction: LedgerDirection;
        amount_centimes: number;
        matched_ledger_entry_id: string | null;
        period_start: string;
        period_end: string;
      }
    | undefined;
  if (!line) throw new Error('سطر الكشف غير موجود.');
  if (line.matched_ledger_entry_id) {
    throw new Error('سطر الكشف هذا مطابق مسبقاً بحركة أخرى.');
  }

  const entry = db
    .prepare(`SELECT id, treasury_account_id, direction, amount_centimes, occurred_on, status FROM ledger_entries WHERE id = ?`)
    .get(input.ledgerEntryId) as
    | {
        id: string;
        treasury_account_id: string;
        direction: LedgerDirection;
        amount_centimes: number;
        occurred_on: string;
        status: string;
      }
    | undefined;
  if (!entry) throw new Error('حركة الخزينة غير موجودة.');
  if (entry.treasury_account_id !== line.treasury_account_id) {
    throw new Error('لا يمكن مطابقة سطر كشف مع حركة من حساب خزينة مختلف (OPN/SDC).');
  }
  if (entry.status !== 'Posted') {
    throw new Error('يمكن مطابقة الحركات المرحّلة المثبتة (Posted) فقط.');
  }
  if (entry.direction !== line.direction) {
    throw new Error('اتجاه الحركة المحاسبية لا يطابق اتجاه سطر الكشف.');
  }
  if (entry.amount_centimes !== line.amount_centimes) {
    throw new Error('مبلغ الحركة المحاسبية لا يطابق مبلغ سطر الكشف.');
  }
  if (entry.occurred_on < line.period_start || entry.occurred_on > line.period_end) {
    throw new Error('تاريخ الحركة المحاسبية يقع خارج فترة الكشف.');
  }

  const alreadyMatched = db
    .prepare(`SELECT id FROM treasury_statement_lines WHERE matched_ledger_entry_id = ?`)
    .get(entry.id);
  if (alreadyMatched) {
    throw new Error('هذه الحركة المحاسبية مطابقة مسبقاً مع سطر كشف آخر.');
  }

  db.prepare(`UPDATE treasury_statement_lines SET matched_ledger_entry_id = ? WHERE id = ?`).run(entry.id, line.id);
}

// ---------- Parties & Party-File Roles ----------

export function createParty(
  db: DatabaseSync,
  input: { displayName: string; partyType: PartyType; notes?: string | null }
): string {
  const displayName = cleanRequiredText(input.displayName, 180, 'اسم الطرف');
  if (input.partyType !== 'Individual' && input.partyType !== 'Organization') {
    throw new Error('نوع الطرف غير صالح.');
  }
  const notes = cleanOptionalText(input.notes, 300, 'ملاحظات الطرف');
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO parties (id, display_name, party_type, notes, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, ?)`
  ).run(id, displayName, input.partyType, notes, Date.now());
  return id;
}

export function assignPartyFileRole(
  db: DatabaseSync,
  input: { partyId: string; officeFileId: string; role: PartyFileRoleType }
): string {
  const validRoles: PartyFileRoleType[] = ['Client', 'Depositor', 'RightsHolder', 'Beneficiary', 'Promoter', 'Bank', 'TaxCollector', 'Other'];
  if (!validRoles.includes(input.role)) {
    throw new Error('دور الطرف في الملف غير صالح.');
  }
  const party = db.prepare(`SELECT id FROM parties WHERE id = ?`).get(input.partyId);
  if (!party) throw new Error('الطرف غير موجود.');
  const file = db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId);
  if (!file) throw new Error('الملف غير موجود.');
  const dup = db
    .prepare(`SELECT id FROM party_file_roles WHERE party_id = ? AND office_file_id = ? AND role = ?`)
    .get(input.partyId, input.officeFileId, input.role);
  if (dup) {
    throw new Error('هذا الطرف يمتلك بالفعل نفس الدور في هذا الملف.');
  }
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO party_file_roles (id, party_id, office_file_id, role, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, ?)`
  ).run(id, input.partyId, input.officeFileId, input.role, Date.now());
  return id;
}

// ---------- Office Files, Legacy Cash Movements & Legacy Office Parties ----------

export function createOfficeFile(
  db: DatabaseSync,
  input: { reference: string; title: string; openedOn: string }
): string {
  const reference = cleanRequiredText(input.reference, 40, 'مرجع الملف');
  const title = cleanRequiredText(input.title, 160, 'عنوان الملف');
  const openedOn = validateIsoDate(input.openedOn, 'تاريخ فتح الملف');
  const existing = db.prepare(`SELECT id FROM office_files WHERE reference = ?`).get(reference);
  if (existing) {
    throw new Error(`مرجع الملف '${reference}' مستخدم مسبقاً.`);
  }
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO office_files (id, reference, title, opened_on, status, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, 'Open', ?)`
  ).run(id, reference, title, openedOn, Date.now());
  return id;
}

export function updateOfficeFileStatus(
  db: DatabaseSync,
  input: { fileId: string; status: 'Closed' | 'Archived' }
): void {
  const file = db.prepare(`SELECT id, status FROM office_files WHERE id = ?`).get(input.fileId) as
    | { id: string; status: string }
    | undefined;
  if (!file) throw new Error('الملف غير موجود.');
  if (input.status === 'Closed' && file.status !== 'Open') {
    throw new Error('يمكن إغلاق الملفات المفتوحة فقط.');
  }
  if (input.status === 'Archived' && file.status === 'Archived') {
    throw new Error('الملف مؤرشف مسبقاً.');
  }
  db.prepare(`UPDATE office_files SET status = ? WHERE id = ?`).run(input.status, input.fileId);
}

export function registerCashMovement(
  db: DatabaseSync,
  input: {
    officeFileId?: string | null;
    kind: LedgerDirection;
    paymentMethod: PaymentMethod;
    fundPool: FundPool;
    amount: string | number;
    occurredOn: string;
    reference?: string | null;
    notes?: string | null;
  }
): string {
  if (input.officeFileId) {
    const file = db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId);
    if (!file) throw new Error('الملف المرتبط غير موجود.');
  }
  const amountCentimes = parseMoneyCentimes(input.amount, { fieldLabel: 'المبلغ' });
  const occurredOn = validateIsoDate(input.occurredOn, 'تاريخ الحركة');
  const reference = cleanOptionalText(input.reference, 120, 'المرجع');
  const notes = cleanOptionalText(input.notes, 500, 'الملاحظات');
  const id = crypto.randomUUID();

  db.prepare(
    `INSERT INTO cash_movements (id, office_file_id, kind, payment_method, fund_pool, settlement_status, settlement_note, settled_at_utc_unix_ms, reference, notes, amount_centimes, occurred_on, recorded_at_utc_unix_ms)
     VALUES (?, ?, ?, ?, ?, 'Pending', NULL, NULL, ?, ?, ?, ?, ?)`
  ).run(id, input.officeFileId || null, input.kind, input.paymentMethod, input.fundPool, reference, notes, amountCentimes, occurredOn, Date.now());
  return id;
}

export function settleCashMovement(
  db: DatabaseSync,
  input: { movementId: string; status: 'Confirmed' | 'Rejected'; note?: string | null }
): void {
  const mov = db.prepare(`SELECT id, settlement_status FROM cash_movements WHERE id = ?`).get(input.movementId) as
    | { id: string; settlement_status: string }
    | undefined;
  if (!mov) throw new Error('الحركة غير موجودة.');
  if (mov.settlement_status !== 'Pending') {
    throw new Error('الحركة تمت تسويتها مسبقاً.');
  }
  const note =
    input.status === 'Rejected'
      ? cleanRequiredText(input.note, 300, 'ملاحظة الرفض')
      : cleanOptionalText(input.note, 300, 'ملاحظة التأكيد');

  db.prepare(`UPDATE cash_movements SET settlement_status = ?, settlement_note = ?, settled_at_utc_unix_ms = ? WHERE id = ?`).run(
    input.status,
    note,
    Date.now(),
    input.movementId
  );
}

export function registerLegacyOfficeParty(
  db: DatabaseSync,
  input: { officeFileId?: string | null; fullName: string; role: LegacyPartyRole }
): string {
  if (input.officeFileId) {
    const file = db.prepare(`SELECT id FROM office_files WHERE id = ?`).get(input.officeFileId);
    if (!file) throw new Error('الملف غير موجود.');
  }
  const fullName = cleanRequiredText(input.fullName, 180, 'الاسم الكامل');
  const id = crypto.randomUUID();
  db.prepare(
    `INSERT INTO office_parties (id, office_file_id, full_name, role, created_at_utc_unix_ms) VALUES (?, ?, ?, ?, ?)`
  ).run(id, input.officeFileId || null, fullName, input.role, Date.now());
  return id;
}

// ---------- Full Workspace Snapshot Read Model ----------

export function getWorkspaceSnapshot(db: DatabaseSync): WorkspaceSnapshotDto {
  const fileRows = db
    .prepare(`SELECT id, reference, title, opened_on, status, created_at_utc_unix_ms FROM office_files ORDER BY created_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    reference: string;
    title: string;
    opened_on: string;
    status: OfficeFileDto['status'];
    created_at_utc_unix_ms: number;
  }>;

  const fileRefMap = new Map(fileRows.map((f) => [f.id, f.reference]));

  const partyRows = db
    .prepare(`SELECT id, display_name, party_type, notes, created_at_utc_unix_ms FROM parties ORDER BY display_name ASC`)
    .all() as Array<{
    id: string;
    display_name: string;
    party_type: PartyType;
    notes: string | null;
    created_at_utc_unix_ms: number;
  }>;
  const partyNameMap = new Map(partyRows.map((p) => [p.id, p.display_name]));

  const accountRows = db
    .prepare(`SELECT id, code, display_name, is_active FROM treasury_accounts ORDER BY code ASC`)
    .all() as Array<{ id: string; code: AccountCode; display_name: string; is_active: number }>;
  const accountCodeMap = new Map(accountRows.map((a) => [a.id, a.code]));

  const ledgerRows = db
    .prepare(
      `SELECT id, treasury_account_id, direction, amount_centimes, occurred_on, recorded_at_utc_unix_ms, status, reference, evidence_reference, notes, posted_at_utc_unix_ms
       FROM ledger_entries ORDER BY occurred_on DESC, recorded_at_utc_unix_ms DESC`
    )
    .all() as Array<{
    id: string;
    treasury_account_id: string;
    direction: LedgerDirection;
    amount_centimes: number;
    occurred_on: string;
    recorded_at_utc_unix_ms: number;
    status: 'PendingEvidence' | 'Posted';
    reference: string | null;
    evidence_reference: string | null;
    notes: string | null;
    posted_at_utc_unix_ms: number | null;
  }>;

  const ledgerEntries: LedgerEntryDto[] = ledgerRows.map((r) => ({
    id: r.id,
    treasuryAccountId: r.treasury_account_id,
    accountCode: accountCodeMap.get(r.treasury_account_id) ?? 'OPN',
    direction: r.direction,
    amountCentimes: r.amount_centimes,
    occurredOn: r.occurred_on,
    recordedAtUtcUnixMs: r.recorded_at_utc_unix_ms,
    status: r.status,
    reference: r.reference,
    evidenceReference: r.evidence_reference,
    notes: r.notes,
    postedAtUtcUnixMs: r.posted_at_utc_unix_ms,
  }));

  const accounts: TreasuryAccountDto[] = accountRows.map((a) => {
    const entries = ledgerEntries.filter((e) => e.treasuryAccountId === a.id);
    const posted = entries.filter((e) => e.status === 'Posted');
    let balance = 0;
    for (const e of posted) {
      balance = e.direction === 'Receipt' ? addCentimes(balance, e.amountCentimes) : subCentimes(balance, e.amountCentimes);
    }
    return {
      id: a.id,
      code: a.code,
      displayName: a.display_name,
      isActive: a.is_active === 1,
      balanceCentimes: balance,
      pendingCount: entries.filter((e) => e.status === 'PendingEvidence').length,
      postedCount: posted.length,
    };
  });

  // Statements + Lines
  const stmtRows = db
    .prepare(
      `SELECT id, treasury_account_id, reference, period_start, period_end, opening_balance_centimes, closing_balance_centimes, recorded_at_utc_unix_ms
       FROM treasury_statements ORDER BY period_end DESC, recorded_at_utc_unix_ms DESC`
    )
    .all() as Array<{
    id: string;
    treasury_account_id: string;
    reference: string;
    period_start: string;
    period_end: string;
    opening_balance_centimes: number;
    closing_balance_centimes: number;
    recorded_at_utc_unix_ms: number;
  }>;

  const stmtLineRows = db
    .prepare(
      `SELECT id, statement_id, treasury_account_id, direction, amount_centimes, occurred_on, reference, description, matched_ledger_entry_id
       FROM treasury_statement_lines ORDER BY occurred_on ASC, id ASC`
    )
    .all() as Array<{
    id: string;
    statement_id: string;
    treasury_account_id: string;
    direction: LedgerDirection;
    amount_centimes: number;
    occurred_on: string;
    reference: string | null;
    description: string | null;
    matched_ledger_entry_id: string | null;
  }>;

  const ledgerById = new Map(ledgerEntries.map((e) => [e.id, e]));
  const matchedLedgerIds = new Set(stmtLineRows.map((l) => l.matched_ledger_entry_id).filter(Boolean) as string[]);

  const statements: TreasuryStatementDto[] = stmtRows.map((s) => {
    const lines = stmtLineRows
      .filter((l) => l.statement_id === s.id)
      .map((l) => {
        const matched = l.matched_ledger_entry_id ? ledgerById.get(l.matched_ledger_entry_id) : undefined;
        return {
          id: l.id,
          statementId: l.statement_id,
          treasuryAccountId: l.treasury_account_id,
          direction: l.direction,
          amountCentimes: l.amount_centimes,
          occurredOn: l.occurred_on,
          reference: l.reference,
          description: l.description,
          matchedLedgerEntryId: l.matched_ledger_entry_id,
          matchedLedgerLabel: matched
            ? `${matched.occurredOn} — ${matched.evidenceReference || matched.reference || matched.id.slice(0, 8)}`
            : null,
        };
      });

    let netLines = 0;
    for (const l of lines) {
      netLines = l.direction === 'Receipt' ? addCentimes(netLines, l.amountCentimes) : subCentimes(netLines, l.amountCentimes);
    }
    const expectedClosingCentimes = addCentimes(s.opening_balance_centimes, netLines);
    const postedInPeriod = ledgerEntries.filter(
      (e) =>
        e.treasuryAccountId === s.treasury_account_id &&
        e.status === 'Posted' &&
        e.occurredOn >= s.period_start &&
        e.occurredOn <= s.period_end
    );

    return {
      id: s.id,
      treasuryAccountId: s.treasury_account_id,
      accountCode: accountCodeMap.get(s.treasury_account_id) ?? 'OPN',
      reference: s.reference,
      periodStart: s.period_start,
      periodEnd: s.period_end,
      openingBalanceCentimes: s.opening_balance_centimes,
      closingBalanceCentimes: s.closing_balance_centimes,
      recordedAtUtcUnixMs: s.recorded_at_utc_unix_ms,
      lines,
      matchedCount: lines.filter((l) => l.matchedLedgerEntryId !== null).length,
      unmatchedLineCount: lines.filter((l) => l.matchedLedgerEntryId === null).length,
      postedInPeriodCount: postedInPeriod.length,
      unmatchedLedgerEntryCount: postedInPeriod.filter((e) => !matchedLedgerIds.has(e.id)).length,
      expectedClosingCentimes,
      differenceCentimes: subCentimes(s.closing_balance_centimes, expectedClosingCentimes),
    };
  });

  // Party File Roles
  const roleRows = db
    .prepare(`SELECT id, party_id, office_file_id, role, created_at_utc_unix_ms FROM party_file_roles ORDER BY created_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    party_id: string;
    office_file_id: string;
    role: PartyFileRoleType;
    created_at_utc_unix_ms: number;
  }>;

  const partyFileRoles: PartyFileRoleDto[] = roleRows.map((r) => ({
    id: r.id,
    partyId: r.party_id,
    partyName: partyNameMap.get(r.party_id) ?? '—',
    officeFileId: r.office_file_id,
    officeFileReference: fileRefMap.get(r.office_file_id) ?? '—',
    role: r.role,
    createdAtUtcUnixMs: r.created_at_utc_unix_ms,
  }));

  // Incoming Loan Cheques + Events
  const loanChequeRows = db
    .prepare(`SELECT * FROM incoming_loan_cheques ORDER BY received_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    bank_party_id: string;
    cheque_number: string;
    cheque_date: string;
    approved_loan_amount_centimes: number;
    released_loan_amount_centimes: number;
    cheque_amount_centimes: number;
    borrower_party_id: string;
    office_file_id: string;
    promoter_party_id: string | null;
    loan_reference: string;
    project_reference: string | null;
    property_unit_reference: string | null;
    received_at_utc_unix_ms: number;
  }>;

  const loanEventRows = db
    .prepare(`SELECT * FROM incoming_loan_cheque_events ORDER BY sequence ASC`)
    .all() as Array<{
    id: string;
    cheque_id: string;
    sequence: number;
    event_type: IncomingLoanChequeDto['currentStatus'];
    occurred_at_utc_unix_ms: number;
    recorded_at_utc_unix_ms: number;
    reference: string | null;
    notes: string | null;
    sdc_ledger_entry_id: string | null;
  }>;

  const loanChequeBySdcEntry = new Map<string, string>();
  const incomingLoanCheques: IncomingLoanChequeDto[] = loanChequeRows.map((c) => {
    const events = loanEventRows
      .filter((ev) => ev.cheque_id === c.id)
      .map((ev) => ({
        id: ev.id,
        chequeId: ev.cheque_id,
        sequence: ev.sequence,
        eventType: ev.event_type,
        occurredAtUtcUnixMs: ev.occurred_at_utc_unix_ms,
        recordedAtUtcUnixMs: ev.recorded_at_utc_unix_ms,
        reference: ev.reference,
        notes: ev.notes,
        sdcLedgerEntryId: ev.sdc_ledger_entry_id,
      }));
    const lastEv = events[events.length - 1];
    const collectedEv = events.find((ev) => ev.eventType === 'Collected' && ev.sdcLedgerEntryId);
    if (collectedEv?.sdcLedgerEntryId) {
      loanChequeBySdcEntry.set(collectedEv.sdcLedgerEntryId, c.cheque_number);
    }
    return {
      id: c.id,
      bankPartyId: c.bank_party_id,
      bankName: partyNameMap.get(c.bank_party_id) ?? '—',
      chequeNumber: c.cheque_number,
      chequeDate: c.cheque_date,
      approvedLoanAmountCentimes: c.approved_loan_amount_centimes,
      releasedLoanAmountCentimes: c.released_loan_amount_centimes,
      chequeAmountCentimes: c.cheque_amount_centimes,
      borrowerPartyId: c.borrower_party_id,
      borrowerName: partyNameMap.get(c.borrower_party_id) ?? '—',
      officeFileId: c.office_file_id,
      officeFileReference: fileRefMap.get(c.office_file_id) ?? '—',
      promoterPartyId: c.promoter_party_id,
      promoterName: c.promoter_party_id ? partyNameMap.get(c.promoter_party_id) ?? null : null,
      loanReference: c.loan_reference,
      projectReference: c.project_reference,
      propertyUnitReference: c.property_unit_reference,
      receivedAtUtcUnixMs: c.received_at_utc_unix_ms,
      currentStatus: lastEv ? lastEv.eventType : 'Received',
      collectedSdcEntryId: collectedEv?.sdcLedgerEntryId ?? null,
      events,
    };
  });

  // SDC Client Entries & Contexts
  const clientEntryRows = db
    .prepare(
      `SELECT e.*, c.office_file_id, c.promoter_party_id, c.rights_holder_party_id, c.project_reference, c.property_unit_reference
       FROM sdc_client_ledger_entries e
       LEFT JOIN sdc_client_ledger_contexts c ON c.ledger_entry_id = e.id
       ORDER BY e.occurred_on ASC, e.recorded_at_utc_unix_ms ASC`
    )
    .all() as Array<{
    id: string;
    party_id: string;
    source_ledger_entry_id: string;
    entry_type: SdcClientLedgerEntryDto['entryType'];
    direction: LedgerDirection;
    amount_centimes: number;
    occurred_on: string;
    recorded_at_utc_unix_ms: number;
    reference: string | null;
    notes: string | null;
    reverses_entry_id: string | null;
    office_file_id: string | null;
    promoter_party_id: string | null;
    rights_holder_party_id: string | null;
    project_reference: string | null;
    property_unit_reference: string | null;
  }>;

  const reversedEntryIds = new Set(clientEntryRows.map((e) => e.reverses_entry_id).filter(Boolean) as string[]);

  const sdcClientEntries: SdcClientLedgerEntryDto[] = clientEntryRows.map((e) => {
    const src = ledgerById.get(e.source_ledger_entry_id);
    return {
      id: e.id,
      partyId: e.party_id,
      partyName: partyNameMap.get(e.party_id) ?? '—',
      sourceLedgerEntryId: e.source_ledger_entry_id,
      sourceReference: src?.reference ?? src?.evidenceReference ?? null,
      entryType: e.entry_type,
      direction: e.direction,
      amountCentimes: e.amount_centimes,
      occurredOn: e.occurred_on,
      recordedAtUtcUnixMs: e.recorded_at_utc_unix_ms,
      reference: e.reference,
      notes: e.notes,
      reversesEntryId: e.reverses_entry_id,
      isReversed: reversedEntryIds.has(e.id),
      officeFileId: e.office_file_id,
      officeFileReference: e.office_file_id ? fileRefMap.get(e.office_file_id) ?? null : null,
      promoterPartyId: e.promoter_party_id,
      promoterName: e.promoter_party_id ? partyNameMap.get(e.promoter_party_id) ?? null : null,
      rightsHolderPartyId: e.rights_holder_party_id,
      rightsHolderName: e.rights_holder_party_id ? partyNameMap.get(e.rights_holder_party_id) ?? null : null,
      projectReference: e.project_reference,
      propertyUnitReference: e.property_unit_reference,
    };
  });

  // Holds & Releases
  const holdRows = db
    .prepare(`SELECT * FROM sdc_allocation_holds ORDER BY created_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    treasury_account_id: string;
    source_ledger_entry_id: string;
    amount_centimes: number;
    reason: string;
    created_at_utc_unix_ms: number;
  }>;
  const releaseRows = db
    .prepare(`SELECT * FROM sdc_allocation_hold_releases ORDER BY released_at_utc_unix_ms ASC`)
    .all() as Array<{
    id: string;
    hold_id: string;
    amount_centimes: number;
    reason: string;
    released_at_utc_unix_ms: number;
  }>;

  const sdcAllocationHolds: SdcAllocationHoldDto[] = holdRows.map((h) => {
    const releases = releaseRows
      .filter((r) => r.hold_id === h.id)
      .map((r) => ({
        id: r.id,
        holdId: r.hold_id,
        amountCentimes: r.amount_centimes,
        reason: r.reason,
        releasedAtUtcUnixMs: r.released_at_utc_unix_ms,
      }));
    const releasedCentimes = releases.reduce((acc, r) => addCentimes(acc, r.amountCentimes), 0);
    const src = ledgerById.get(h.source_ledger_entry_id);
    return {
      id: h.id,
      treasuryAccountId: h.treasury_account_id,
      sourceLedgerEntryId: h.source_ledger_entry_id,
      sourceReference: src?.reference ?? src?.evidenceReference ?? null,
      amountCentimes: h.amount_centimes,
      releasedCentimes,
      remainingCentimes: Math.max(0, h.amount_centimes - releasedCentimes),
      reason: h.reason,
      createdAtUtcUnixMs: h.created_at_utc_unix_ms,
      releases,
    };
  });

  // Deposits + Verifications + Settlements
  const depositRows = db.prepare(`SELECT * FROM office_deposits ORDER BY created_at_utc_unix_ms DESC`).all() as Array<{
    id: string;
    treasury_account_id: string;
    office_file_id: string;
    depositor_party_id: string;
    rights_holder_party_id: string;
    beneficiary_party_id: string | null;
    original_amount_centimes: number;
    occurred_on: string;
    reference: string;
    notes: string | null;
    created_at_utc_unix_ms: number;
    status: OfficeDepositDto['status'];
    source_ledger_entry_id: string | null;
  }>;
  const depositRefBySourceId = new Map<string, string>();
  for (const d of depositRows) {
    if (d.source_ledger_entry_id) depositRefBySourceId.set(d.source_ledger_entry_id, d.reference);
  }

  // SDC Source Receipts Summary
  const sdcPostedReceipts = ledgerEntries.filter(
    (e) => e.treasuryAccountId === SDC_ACCOUNT_ID && e.status === 'Posted' && e.direction === 'Receipt'
  );
  const sdcSourceReceipts: SdcSourceReceiptDto[] = sdcPostedReceipts.map((src) => {
    let allocated = 0;
    for (const ce of clientEntryRows) {
      if (ce.source_ledger_entry_id !== src.id) continue;
      if (ce.entry_type === 'Allocation') allocated = addCentimes(allocated, ce.amount_centimes);
      if (ce.entry_type === 'Correction' && ce.direction === 'Disbursement') {
        allocated = subCentimes(allocated, ce.amount_centimes);
      }
    }
    const held = sdcAllocationHolds
      .filter((h) => h.sourceLedgerEntryId === src.id)
      .reduce((acc, h) => addCentimes(acc, h.remainingCentimes), 0);
    const linkedDepositRef = depositRefBySourceId.get(src.id) ?? null;
    // If linked to an office deposit, zero is available for client allocation (mutual exclusivity)
    const available = linkedDepositRef ? 0 : Math.max(0, src.amountCentimes - allocated - held);
    return {
      id: src.id,
      occurredOn: src.occurredOn,
      amountCentimes: src.amountCentimes,
      reference: src.reference,
      evidenceReference: src.evidenceReference,
      notes: src.notes,
      allocatedCentimes: allocated,
      heldCentimes: held,
      availableCentimes: available,
      linkedLoanChequeNumber: loanChequeBySdcEntry.get(src.id) ?? null,
      linkedDepositReference: linkedDepositRef,
    };
  });

  // Client Balances
  const clientBalances: ClientBalanceSummaryDto[] = partyRows.map((p) => {
    const entries = clientEntryRows.filter((e) => e.party_id === p.id);
    let alloc = 0;
    let pay = 0;
    let bal = 0;
    for (const e of entries) {
      if (e.direction === 'Receipt') {
        bal = addCentimes(bal, e.amount_centimes);
        if (e.entry_type === 'Allocation') alloc = addCentimes(alloc, e.amount_centimes);
      } else {
        bal = subCentimes(bal, e.amount_centimes);
        if (e.entry_type === 'Payment') pay = addCentimes(pay, e.amount_centimes);
      }
    }
    return {
      partyId: p.id,
      partyName: p.display_name,
      partyType: p.party_type,
      balanceCentimes: bal,
      allocationsCentimes: alloc,
      paymentsCentimes: pay,
    };
  });

  // Tax Verifications, Settlements & Deposit Cheques
  const taxVerifRows = db.prepare(`SELECT * FROM tax_verifications`).all() as Array<{
    id: string;
    deposit_id: string;
    document_reference: string;
    document_date: string;
    tax_office_party_id: string;
    documented_debt_amount_centimes: number;
    notes: string | null;
    verified_at_utc_unix_ms: number;
  }>;
  const settlementRows = db.prepare(`SELECT * FROM deposit_settlements`).all() as Array<{
    id: string;
    deposit_id: string;
    tax_verification_id: string;
    original_amount_centimes: number;
    tax_amount_centimes: number;
    net_amount_centimes: number;
    created_at_utc_unix_ms: number;
  }>;
  const settlementChequeRows = db.prepare(`SELECT * FROM deposit_settlement_cheques`).all() as Array<{
    id: string;
    settlement_id: string;
    treasury_account_id: string;
    payee_party_id: string;
    cheque_type: 'Tax' | 'Net';
    amount_centimes: number;
    created_at_utc_unix_ms: number;
  }>;
  const settlementChequeEventRows = db
    .prepare(`SELECT * FROM deposit_settlement_cheque_events ORDER BY sequence ASC`)
    .all() as Array<{
    id: string;
    cheque_id: string;
    sequence: number;
    event_type: DepositSettlementChequeDto['events'][number]['eventType'];
    occurred_at_utc_unix_ms: number;
    recorded_at_utc_unix_ms: number;
    cheque_number: string | null;
    cheque_date: string | null;
    evidence_reference: string | null;
    notes: string | null;
    treasury_ledger_entry_id: string | null;
  }>;
  const settlementChequeBatchEventRows = db
    .prepare(`SELECT * FROM deposit_settlement_cheque_batch_events ORDER BY sequence ASC`)
    .all() as Array<{
    id: string;
    cheque_id: string;
    sequence: number;
    event_type: 'ConsolidatedIntoPromoterBatch' | 'PaidThroughPromoterBatch';
    occurred_at_utc_unix_ms: number;
    promoter_payment_batch_id: string;
    promoter_payment_batch_line_id: string;
    promoter_payment_cheque_id: string | null;
    evidence_reference: string | null;
  }>;

  const officeDeposits: OfficeDepositDto[] = depositRows.map((d) => {
    const tv = taxVerifRows.find((t) => t.deposit_id === d.id);
    const st = settlementRows.find((s) => s.deposit_id === d.id);
    const cheques: DepositSettlementChequeDto[] = st
      ? settlementChequeRows
          .filter((c) => c.settlement_id === st.id)
          .map((c) => {
            const evs = settlementChequeEventRows
              .filter((e) => e.cheque_id === c.id)
              .map((e) => ({
                id: e.id,
                chequeId: e.cheque_id,
                sequence: e.sequence,
                eventType: e.event_type,
                occurredAtUtcUnixMs: e.occurred_at_utc_unix_ms,
                recordedAtUtcUnixMs: e.recorded_at_utc_unix_ms,
                chequeNumber: e.cheque_number,
                chequeDate: e.cheque_date,
                evidenceReference: e.evidence_reference,
                notes: e.notes,
                treasuryLedgerEntryId: e.treasury_ledger_entry_id,
              }));
            const bevs = settlementChequeBatchEventRows
              .filter((b) => b.cheque_id === c.id)
              .map((b) => ({
                id: b.id,
                chequeId: b.cheque_id,
                sequence: b.sequence,
                eventType: b.event_type,
                occurredAtUtcUnixMs: b.occurred_at_utc_unix_ms,
                promoterPaymentBatchId: b.promoter_payment_batch_id,
                promoterPaymentBatchLineId: b.promoter_payment_batch_line_id,
                promoterPaymentChequeId: b.promoter_payment_cheque_id,
                evidenceReference: b.evidence_reference,
              }));
            const lastB = bevs[bevs.length - 1];
            const lastE = evs[evs.length - 1];
            const currentStatus = lastB ? lastB.eventType : lastE ? lastE.eventType : 'Prepared';
            return {
              id: c.id,
              settlementId: c.settlement_id,
              treasuryAccountId: c.treasury_account_id,
              accountCode: accountCodeMap.get(c.treasury_account_id) ?? 'OPN',
              payeePartyId: c.payee_party_id,
              payeeName: partyNameMap.get(c.payee_party_id) ?? '—',
              chequeType: c.cheque_type,
              amountCentimes: c.amount_centimes,
              currentStatus,
              isBatchConsolidated: bevs.length > 0,
              consolidatedBatchId: bevs[0]?.promoterPaymentBatchId ?? null,
              events: evs,
              batchEvents: bevs,
            };
          })
      : [];

    return {
      id: d.id,
      treasuryAccountId: d.treasury_account_id,
      accountCode: accountCodeMap.get(d.treasury_account_id) ?? 'OPN',
      officeFileId: d.office_file_id,
      officeFileReference: fileRefMap.get(d.office_file_id) ?? '—',
      depositorPartyId: d.depositor_party_id,
      depositorName: partyNameMap.get(d.depositor_party_id) ?? '—',
      rightsHolderPartyId: d.rights_holder_party_id,
      rightsHolderName: partyNameMap.get(d.rights_holder_party_id) ?? '—',
      beneficiaryPartyId: d.beneficiary_party_id,
      beneficiaryName: d.beneficiary_party_id ? partyNameMap.get(d.beneficiary_party_id) ?? null : null,
      originalAmountCentimes: d.original_amount_centimes,
      occurredOn: d.occurred_on,
      reference: d.reference,
      notes: d.notes,
      sourceLedgerEntryId: d.source_ledger_entry_id,
      status: d.status,
      createdAtUtcUnixMs: d.created_at_utc_unix_ms,
      taxVerification: tv
        ? {
            id: tv.id,
            documentReference: tv.document_reference,
            documentDate: tv.document_date,
            taxOfficePartyId: tv.tax_office_party_id,
            taxOfficeName: partyNameMap.get(tv.tax_office_party_id) ?? '—',
            documentedDebtAmountCentimes: tv.documented_debt_amount_centimes,
            notes: tv.notes,
            verifiedAtUtcUnixMs: tv.verified_at_utc_unix_ms,
          }
        : null,
      settlement: st
        ? {
            id: st.id,
            originalAmountCentimes: st.original_amount_centimes,
            taxAmountCentimes: st.tax_amount_centimes,
            netAmountCentimes: st.net_amount_centimes,
            createdAtUtcUnixMs: st.created_at_utc_unix_ms,
            cheques,
          }
        : null,
    };
  });

  // Promoter Batches + Lines + Cheques
  const batchRows = db
    .prepare(`SELECT * FROM promoter_payment_batches ORDER BY created_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    promoter_party_id: string;
    treasury_account_id: string;
    period_start: string;
    period_end: string;
    status: PromoterBatchDto['status'];
    total_amount_centimes: number;
    created_at_utc_unix_ms: number;
    approved_at_utc_unix_ms: number | null;
  }>;

  const allocLineRows = db.prepare(`SELECT * FROM promoter_payment_batch_lines`).all() as Array<{
    id: string;
    batch_id: string;
    allocation_entry_id: string;
    source_ledger_entry_id: string;
    client_name: string;
    office_file_id: string;
    office_file_reference: string;
    project_reference: string | null;
    property_unit_reference: string | null;
    source_type: 'BankLoanAllocation' | 'ClientReceiptAllocation';
    source_date: string;
    allocation_date: string;
    source_reference: string;
    funding_reference: string | null;
    funding_party_name: string | null;
    source_amount_centimes: number;
    original_allocated_amount_centimes: number;
    corrected_amount_centimes: number;
    reserved_before_draft_centimes: number;
    available_at_draft_centimes: number;
    proposed_amount_centimes: number;
    corrected_at_approval_centimes: number | null;
    reserved_at_approval_centimes: number | null;
    available_at_approval_centimes: number | null;
    decision: PromoterBatchLineDto['decision'];
    review_reason: string | null;
  }>;

  const netLineRows = db.prepare(`SELECT * FROM promoter_payment_batch_deposit_net_lines`).all() as Array<{
    id: string;
    batch_id: string;
    deposit_id: string;
    settlement_cheque_id: string;
    source_ledger_entry_id: string;
    office_file_id: string;
    source_date: string;
    source_reference: string;
    funding_reference: string | null;
    funding_party_name: string | null;
    source_amount_centimes: number;
    tax_amount_centimes: number;
    net_amount_centimes: number;
    available_at_draft_centimes: number;
    proposed_amount_centimes: number;
    reserved_at_approval_centimes: number | null;
    available_at_approval_centimes: number | null;
    decision: PromoterBatchLineDto['decision'];
    review_reason: string | null;
  }>;

  const promoterChequeRows = db.prepare(`SELECT * FROM promoter_payment_cheques`).all() as Array<{
    id: string;
    batch_id: string;
    treasury_account_id: string;
    payee_party_id: string;
    cheque_number: string;
    cheque_date: string;
    amount_centimes: number;
    issued_at_utc_unix_ms: number;
  }>;
  const promoterChequeEventRows = db
    .prepare(`SELECT * FROM promoter_payment_cheque_events ORDER BY sequence ASC`)
    .all() as Array<{
    id: string;
    cheque_id: string;
    sequence: number;
    event_type: PromoterPaymentChequeDto['currentStatus'];
    occurred_at_utc_unix_ms: number;
    recorded_at_utc_unix_ms: number;
    evidence_reference: string | null;
    notes: string | null;
    treasury_ledger_entry_id: string | null;
  }>;

  const promoterBatches: PromoterBatchDto[] = batchRows.map((b) => {
    const aLines: PromoterBatchLineDto[] = allocLineRows
      .filter((l) => l.batch_id === b.id)
      .map((l) => ({
        id: l.id,
        batchId: l.batch_id,
        lineKind: 'Allocation' as const,
        allocationEntryId: l.allocation_entry_id,
        depositId: null,
        settlementChequeId: null,
        sourceLedgerEntryId: l.source_ledger_entry_id,
        clientName: l.client_name,
        officeFileId: l.office_file_id,
        officeFileReference: l.office_file_reference,
        projectReference: l.project_reference,
        propertyUnitReference: l.property_unit_reference,
        sourceDate: l.source_date,
        allocationDate: l.allocation_date,
        sourceReference: l.source_reference,
        fundingReference: l.funding_reference,
        fundingPartyName: l.funding_party_name,
        sourceAmountCentimes: l.source_amount_centimes,
        originalAllocatedAmountCentimes: l.original_allocated_amount_centimes,
        correctedAmountCentimes: l.corrected_amount_centimes,
        reservedBeforeDraftCentimes: l.reserved_before_draft_centimes,
        availableAtDraftCentimes: l.available_at_draft_centimes,
        proposedAmountCentimes: l.proposed_amount_centimes,
        correctedAtApprovalCentimes: l.corrected_at_approval_centimes,
        reservedAtApprovalCentimes: l.reserved_at_approval_centimes,
        availableAtApprovalCentimes: l.available_at_approval_centimes,
        decision: l.decision,
        reviewReason: l.review_reason,
      }));
    const nLines: PromoterBatchLineDto[] = netLineRows
      .filter((l) => l.batch_id === b.id)
      .map((l) => ({
        id: l.id,
        batchId: l.batch_id,
        lineKind: 'DepositNet' as const,
        allocationEntryId: null,
        depositId: l.deposit_id,
        settlementChequeId: l.settlement_cheque_id,
        sourceLedgerEntryId: l.source_ledger_entry_id,
        clientName: null,
        officeFileId: l.office_file_id,
        officeFileReference: fileRefMap.get(l.office_file_id) ?? '—',
        projectReference: null,
        propertyUnitReference: null,
        sourceDate: l.source_date,
        allocationDate: null,
        sourceReference: l.source_reference,
        fundingReference: l.funding_reference,
        fundingPartyName: l.funding_party_name,
        sourceAmountCentimes: l.source_amount_centimes,
        originalAllocatedAmountCentimes: l.source_amount_centimes,
        correctedAmountCentimes: l.tax_amount_centimes,
        reservedBeforeDraftCentimes: 0,
        availableAtDraftCentimes: l.available_at_draft_centimes,
        proposedAmountCentimes: l.proposed_amount_centimes,
        correctedAtApprovalCentimes: null,
        reservedAtApprovalCentimes: l.reserved_at_approval_centimes,
        availableAtApprovalCentimes: l.available_at_approval_centimes,
        decision: l.decision,
        reviewReason: l.review_reason,
      }));
    const combinedLines = [...aLines, ...nLines].sort((x, y) => {
      if (x.sourceDate !== y.sourceDate) return x.sourceDate.localeCompare(y.sourceDate);
      return (x.allocationDate ?? '').localeCompare(y.allocationDate ?? '');
    });

    const pChequeRow = promoterChequeRows.find((c) => c.batch_id === b.id);
    const pCheque: PromoterPaymentChequeDto | null = pChequeRow
      ? (() => {
          const evs = promoterChequeEventRows
            .filter((e) => e.cheque_id === pChequeRow.id)
            .map((e) => ({
              id: e.id,
              chequeId: e.cheque_id,
              sequence: e.sequence,
              eventType: e.event_type,
              occurredAtUtcUnixMs: e.occurred_at_utc_unix_ms,
              recordedAtUtcUnixMs: e.recorded_at_utc_unix_ms,
              evidenceReference: e.evidence_reference,
              notes: e.notes,
              treasuryLedgerEntryId: e.treasury_ledger_entry_id,
            }));
          const lastEv = evs[evs.length - 1];
          return {
            id: pChequeRow.id,
            batchId: pChequeRow.batch_id,
            treasuryAccountId: pChequeRow.treasury_account_id,
            payeePartyId: pChequeRow.payee_party_id,
            payeeName: partyNameMap.get(pChequeRow.payee_party_id) ?? '—',
            chequeNumber: pChequeRow.cheque_number,
            chequeDate: pChequeRow.cheque_date,
            amountCentimes: pChequeRow.amount_centimes,
            issuedAtUtcUnixMs: pChequeRow.issued_at_utc_unix_ms,
            currentStatus: lastEv ? lastEv.eventType : 'Issued',
            events: evs,
          };
        })()
      : null;

    return {
      id: b.id,
      promoterPartyId: b.promoter_party_id,
      promoterName: partyNameMap.get(b.promoter_party_id) ?? '—',
      treasuryAccountId: b.treasury_account_id,
      periodStart: b.period_start,
      periodEnd: b.period_end,
      status: b.status,
      totalAmountCentimes: b.total_amount_centimes,
      createdAtUtcUnixMs: b.created_at_utc_unix_ms,
      approvedAtUtcUnixMs: b.approved_at_utc_unix_ms,
      lines: combinedLines,
      cheque: pCheque,
    };
  });

  // Legacy Cash Movements & Legacy Parties
  const movRows = db
    .prepare(`SELECT * FROM cash_movements ORDER BY recorded_at_utc_unix_ms DESC LIMIT 200`)
    .all() as Array<{
    id: string;
    office_file_id: string | null;
    kind: LedgerDirection;
    payment_method: PaymentMethod;
    fund_pool: FundPool;
    settlement_status: CashMovementDto['settlementStatus'];
    settlement_note: string | null;
    settled_at_utc_unix_ms: number | null;
    reference: string | null;
    notes: string | null;
    amount_centimes: number;
    occurred_on: string;
    recorded_at_utc_unix_ms: number;
  }>;

  const cashMovements: CashMovementDto[] = movRows.map((m) => ({
    id: m.id,
    officeFileId: m.office_file_id,
    officeFileReference: m.office_file_id ? fileRefMap.get(m.office_file_id) ?? null : null,
    kind: m.kind,
    paymentMethod: m.payment_method,
    fundPool: m.fund_pool,
    settlementStatus: m.settlement_status,
    settlementNote: m.settlement_note,
    settledAtUtcUnixMs: m.settled_at_utc_unix_ms,
    reference: m.reference,
    notes: m.notes,
    amountCentimes: m.amount_centimes,
    occurredOn: m.occurred_on,
    recordedAtUtcUnixMs: m.recorded_at_utc_unix_ms,
  }));

  const legacyPartyRows = db
    .prepare(`SELECT * FROM office_parties ORDER BY created_at_utc_unix_ms DESC`)
    .all() as Array<{
    id: string;
    office_file_id: string | null;
    full_name: string;
    role: LegacyPartyRole;
    created_at_utc_unix_ms: number;
  }>;
  const officeParties: OfficePartyDto[] = legacyPartyRows.map((p) => ({
    id: p.id,
    officeFileId: p.office_file_id,
    officeFileReference: p.office_file_id ? fileRefMap.get(p.office_file_id) ?? null : null,
    fullName: p.full_name,
    role: p.role,
    createdAtUtcUnixMs: p.created_at_utc_unix_ms,
  }));

  const officeFiles: OfficeFileDto[] = fileRows.map((f) => ({
    id: f.id,
    reference: f.reference,
    title: f.title,
    openedOn: f.opened_on,
    status: f.status,
    createdAtUtcUnixMs: f.created_at_utc_unix_ms,
  }));

  const totalMovementsCount = (db.prepare(`SELECT COUNT(*) AS cnt FROM cash_movements`).get() as { cnt: number }).cnt;

  return {
    kpis: {
      totalFiles: officeFiles.length,
      openFiles: officeFiles.filter((f) => f.status === 'Open').length,
      totalMovements: totalMovementsCount,
    },
    accounts,
    opnLedgerEntries: ledgerEntries.filter((e) => e.accountCode === 'OPN'),
    sdcLedgerEntries: ledgerEntries.filter((e) => e.accountCode === 'SDC'),
    statements,
    parties: partyRows.map((p) => ({
      id: p.id,
      displayName: p.display_name,
      partyType: p.party_type,
      notes: p.notes,
      createdAtUtcUnixMs: p.created_at_utc_unix_ms,
    })),
    partyFileRoles,
    sdcSourceReceipts,
    sdcAllocationHolds,
    sdcClientEntries,
    clientBalances,
    incomingLoanCheques,
    officeDeposits,
    promoterBatches,
    officeFiles,
    cashMovements,
    officeParties,
  };
}
