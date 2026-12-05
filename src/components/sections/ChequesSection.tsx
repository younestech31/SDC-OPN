import React, { useMemo, useState } from 'react';
import { comptaApi } from '../../api/client.js';
import type {
  ChequeLifecycleEventType,
  LoanChequeEventType,
  WorkspaceSnapshotDto,
} from '../../types/compta.js';
import { formatDateFr, formatDzdCurrency, isolateLtr, todayIso } from '../../utils/format.js';
import { AmountInput, CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';
import { SubledgerAndLoansSection } from './SubledgerAndLoansSection.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

type ChequeKind = 'incoming' | 'settlement' | 'promoter';

interface ChequeRow {
  key: string;
  kind: ChequeKind;
  number: string;
  date: string | null;
  amountCentimes: number;
  party: string;
  status: string;
  statusLabel: string;
  accountCode: 'OPN' | 'SDC';
}

const KIND_LABELS: Record<ChequeKind, string> = {
  incoming: 'قرض وارد',
  settlement: 'تسوية (ضريبة/صافي)',
  promoter: 'مرقي',
};

const STATUS_OPTIONS = [
  { value: 'all', label: 'كل الحالات' },
  { value: 'pending', label: 'قيد التحصيل / معلق' },
  { value: 'issued', label: 'مُصدر' },
  { value: 'delivered', label: 'مُسلّم' },
  { value: 'cleared', label: 'محصّل / مخصوم' },
  { value: 'other', label: 'مرفوض / مُلغى / مُعاد' },
];

function statusCategory(status: string): string {
  if (status === 'Received' || status === 'Deposited' || status === 'PendingCollection' || status === 'Prepared')
    return 'pending';
  if (status === 'Issued') return 'issued';
  if (status === 'Delivered') return 'delivered';
  if (status === 'Cleared' || status === 'Collected' || status === 'Settled') return 'cleared';
  return 'other';
}

export const ChequesSection: React.FC<Props> = ({ snapshot, onUpdated, onError }) => {
  const [kindFilter, setKindFilter] = useState<'all' | ChequeKind>('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [selectedKey, setSelectedKey] = useState('');

  // Lifecycle action form (shared across the three cheque families)
  const [eventType, setEventType] = useState('');
  const [actionRef, setActionRef] = useState('');
  const [actionNotes, setActionNotes] = useState('');
  const [actionEvidence, setActionEvidence] = useState('');
  const [chequeNumber, setChequeNumber] = useState('');
  const [chequeDate, setChequeDate] = useState(todayIso());
  const [ledgerEntryId, setLedgerEntryId] = useState('');
  const [busy, setBusy] = useState(false);

  const rows = useMemo<ChequeRow[]>(() => {
    const incoming: ChequeRow[] = snapshot.incomingLoanCheques.map((c) => ({
      key: `incoming:${c.id}`,
      kind: 'incoming',
      number: c.chequeNumber,
      date: c.chequeDate,
      amountCentimes: c.chequeAmountCentimes,
      party: c.borrowerName,
      status: c.currentStatus,
      statusLabel: c.currentStatus,
      accountCode: 'SDC' as const,
    }));

    const settlement: ChequeRow[] = snapshot.officeDeposits.flatMap((d) =>
      (d.settlement?.cheques ?? []).map((c) => ({
        key: `settlement:${c.id}`,
        kind: 'settlement' as const,
        number: c.events.find((ev) => ev.chequeNumber)?.chequeNumber ?? '—',
        date: c.events.find((ev) => ev.chequeDate)?.chequeDate ?? null,
        amountCentimes: c.amountCentimes,
        party: c.payeeName,
        status: c.currentStatus,
        statusLabel: `${c.chequeType === 'Tax' ? 'ضريبة' : 'صافي'} · ${c.currentStatus}`,
        accountCode: (c.accountCode === 'OPN' ? 'OPN' : 'SDC') as 'OPN' | 'SDC',
      }))
    );

    const promoter: ChequeRow[] = snapshot.promoterBatches
      .filter((b) => b.cheque)
      .map((b) => ({
        key: `promoter:${b.cheque!.id}`,
        kind: 'promoter',
        number: b.cheque!.chequeNumber,
        date: b.cheque!.chequeDate,
        amountCentimes: b.cheque!.amountCentimes,
        party: b.cheque!.payeeName,
        status: b.cheque!.currentStatus,
        statusLabel: b.cheque!.currentStatus,
        accountCode: 'SDC' as const,
      }));

    return [...incoming, ...settlement, ...promoter];
  }, [snapshot]);

  const filteredRows = useMemo(
    () =>
      rows.filter(
        (row) =>
          (kindFilter === 'all' || row.kind === kindFilter) &&
          (statusFilter === 'all' || statusCategory(row.status) === statusFilter)
      ),
    [rows, kindFilter, statusFilter]
  );

  const selectedRow = useMemo(
    () => rows.find((row) => row.key === selectedKey) ?? null,
    [rows, selectedKey]
  );

  const selectedDisbursementCandidates = useMemo(() => {
    if (!selectedRow) return [];
    const pool =
      selectedRow.accountCode === 'OPN' ? snapshot.opnLedgerEntries : snapshot.sdcLedgerEntries;
    return pool.filter(
      (e) =>
        e.status === 'Posted' &&
        e.direction === 'Disbursement' &&
        e.amountCentimes === selectedRow.amountCentimes
    );
  }, [selectedRow, snapshot]);

  const collectedReceiptCandidates = useMemo(() => {
    if (!selectedRow) return [];
    return snapshot.sdcLedgerEntries.filter(
      (e) =>
        e.status === 'Posted' &&
        e.direction === 'Receipt' &&
        e.amountCentimes === selectedRow.amountCentimes
    );
  }, [selectedRow, snapshot]);

  const handleAction = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedRow || !eventType) return;
    setBusy(true);
    try {
      let res: { snapshot: WorkspaceSnapshotDto };
      if (selectedRow.kind === 'incoming') {
        res = await comptaApi.recordLoanChequeEvent(selectedRow.key.split(':')[1], {
          eventType: eventType as LoanChequeEventType,
          reference: actionRef || undefined,
          notes: actionNotes || undefined,
          sdcLedgerEntryId: eventType === 'Collected' ? ledgerEntryId : undefined,
        });
      } else if (selectedRow.kind === 'settlement') {
        const settlementBody: Record<string, string> = { eventType };
        if (chequeNumber) settlementBody.chequeNumber = chequeNumber;
        if (eventType === 'Issued') settlementBody.chequeDate = chequeDate;
        if (actionEvidence) settlementBody.evidenceReference = actionEvidence;
        if (actionNotes) settlementBody.notes = actionNotes;
        if (eventType === 'Cleared') settlementBody.treasuryLedgerEntryId = ledgerEntryId;
        res = await comptaApi.recordSettlementChequeEvent(selectedRow.key.split(':')[1], settlementBody);
      } else {
        res = await comptaApi.recordPromoterChequeEvent(selectedRow.key.split(':')[1], {
          eventType,
          evidenceReference: actionEvidence || undefined,
          notes: actionNotes || undefined,
          treasuryLedgerEntryId: eventType === 'Cleared' ? ledgerEntryId : undefined,
        });
      }
      setEventType('');
      setActionRef('');
      setActionNotes('');
      setActionEvidence('');
      setChequeNumber('');
      setLedgerEntryId('');
      onUpdated(res.snapshot, `تم تحديث دورة حياة الشيك المحدد (${KIND_LABELS[selectedRow.kind]}).`);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تنفيذ الحدث على الشيك.');
    } finally {
      setBusy(false);
    }
  };

  const eventOptions: string[] =
    selectedRow?.kind === 'incoming'
      ? ['Deposited', 'PendingCollection', 'Collected', 'Returned', 'Rejected', 'Cancelled']
      : ['Issued', 'Delivered', 'Cleared', 'Returned', 'Rejected', 'Cancelled'];

  return (
    <div className="space-y-6">
      {/* Unified cheque centre */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">مركز الشيكات الموحّد</h3>
          <p className="text-xs text-[#64748B]">
            شيكات القروض الواردة + شيكات التسوية (ضريبة/صافي) + شيكات المرقّين — مع تصفية بالحالة وإدارة دورة الحياة.
          </p>
        </div>

        <div className="flex flex-wrap items-end gap-3">
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">النوع</label>
            <select
              value={kindFilter}
              onChange={(e) => setKindFilter(e.target.value as 'all' | ChequeKind)}
              className="h-9 px-3 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="all">كل الشيكات</option>
              <option value="incoming">شيكات القروض الواردة</option>
              <option value="settlement">شيكات التسوية</option>
              <option value="promoter">شيكات المرقّين</option>
            </select>
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الحالة</label>
            <select
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              className="h-9 px-3 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              {STATUS_OPTIONS.map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
          </div>
          <div className="text-xs text-[#64748B] tabular-nums pb-2">
            المعروض: {filteredRows.length} / {rows.length}
          </div>
        </div>

        <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-72 overflow-y-auto">
          <table className="w-full text-xs text-right border-collapse">
            <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
              <tr>
                <th className="p-2.5 font-semibold">النوع</th>
                <th className="p-2.5 font-semibold">رقم الشيك</th>
                <th className="p-2.5 font-semibold">التاريخ</th>
                <th className="p-2.5 font-semibold">المبلغ (دج)</th>
                <th className="p-2.5 font-semibold">الطرف</th>
                <th className="p-2.5 font-semibold">الحالة</th>
              </tr>
            </thead>
            <tbody>
              {filteredRows.length === 0 ? (
                <tr>
                  <td colSpan={6} className="p-4 text-center text-[#64748B]">
                    لا توجد شيكات مطابقة للتصفية الحالية.
                  </td>
                </tr>
              ) : (
                filteredRows.map((row) => (
                  <tr
                    key={row.key}
                    onClick={() => setSelectedKey(row.key)}
                    className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                      selectedKey === row.key ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <td className="p-2.5 font-medium whitespace-nowrap">{KIND_LABELS[row.kind]}</td>
                    <td className="p-2.5"><CodeValue value={row.number} /></td>
                    <td className="p-2.5 tabular-nums whitespace-nowrap">
                      {row.date ? <DateValue isoDate={row.date} /> : '—'}
                    </td>
                    <td className="p-2.5 font-bold amount-cell"><DzdAmount centimes={row.amountCentimes} /></td>
                    <td className="p-2.5">{row.party}</td>
                    <td className="p-2.5 font-semibold whitespace-nowrap text-[#475569]">{row.statusLabel}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>

        {/* Lifecycle action form for the selected cheque */}
        <form onSubmit={handleAction} className="pt-3 border-t border-slate-100 space-y-2.5">
          <div className="text-xs font-semibold text-[#475569]">
            دورة حياة الشيك المحدد:{' '}
            <span className="text-[#203A5C]">
              {selectedRow
                ? `${KIND_LABELS[selectedRow.kind]} ${isolateLtr(selectedRow.number)} — ${formatDzdCurrency(selectedRow.amountCentimes)}`
                : 'اختر شيكاً من الجدول أعلاه'}
            </span>
          </div>
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-2 items-end">
            <select
              value={eventType}
              onChange={(e) => setEventType(e.target.value)}
              disabled={!selectedRow}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white disabled:bg-slate-50"
            >
              <option value="">حدث الشيك...</option>
              {eventOptions.map((ev) => (
                <option key={ev} value={ev}>
                  {ev}
                </option>
              ))}
            </select>

            {(eventType === 'Deposited' || eventType === 'PendingCollection' || eventType === 'Collected') && (
              <input
                type="text"
                dir="auto"
                value={actionRef}
                onChange={(e) => setActionRef(e.target.value)}
                placeholder="مرجع الحدث (إجباري للإيداع/التجميع)..."
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
              />
            )}

            {eventType === 'Issued' && (
              <>
                <input
                  type="text"
                  dir="auto"
                  value={chequeNumber}
                  onChange={(e) => setChequeNumber(e.target.value)}
                  placeholder="رقم الشيك (إجباري)..."
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
                  required
                />
                <input
                  type="date"
                  dir="ltr"
                  value={chequeDate}
                  onChange={(e) => setChequeDate(e.target.value)}
                  className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
                  required
                />
              </>
            )}

            {(eventType === 'Cleared') && (
              <select
                value={ledgerEntryId}
                onChange={(e) => setLedgerEntryId(e.target.value)}
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                required
              >
                <option value="">قيد المصروف المرحّل المطابق (إجباري)...</option>
                {selectedDisbursementCandidates.map((e) => (
                  <option key={e.id} value={e.id}>
                    {formatDateFr(e.occurredOn)} — {formatDzdCurrency(e.amountCentimes)} —{' '}
                    {isolateLtr(e.evidenceReference || e.reference || e.id.slice(0, 8))}
                  </option>
                ))}
              </select>
            )}

            {(eventType === 'Collected') && (
              <select
                value={ledgerEntryId}
                onChange={(e) => setLedgerEntryId(e.target.value)}
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                required
              >
                <option value="">قيد القبض SDC المرحّل المطابق بالمبلغ (إجباري)...</option>
                {collectedReceiptCandidates.map((e) => (
                  <option key={e.id} value={e.id}>
                    {formatDateFr(e.occurredOn)} — {formatDzdCurrency(e.amountCentimes)} —{' '}
                    {isolateLtr(e.reference || e.id.slice(0, 8))}
                  </option>
                ))}
              </select>
            )}

            {(eventType === 'Returned' || eventType === 'Rejected' || eventType === 'Cancelled') && (
              <input
                type="text"
                value={actionNotes}
                onChange={(e) => setActionNotes(e.target.value)}
                placeholder="السبب (إجباري)..."
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
                required
              />
            )}

            {(eventType === 'Delivered' || eventType === 'Cleared') && (
              <input
                type="text"
                dir="auto"
                value={actionEvidence}
                onChange={(e) => setActionEvidence(e.target.value)}
                placeholder="مرجع الإثبات (إجباري)..."
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
                required
              />
            )}

            <button
              type="submit"
              disabled={busy || !selectedRow || !eventType}
              className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
            >
              تنفيذ الحدث
            </button>
          </div>
        </form>
      </div>

      {/* Incoming loan cheque registration & full detail (module component reused) */}
      <SubledgerAndLoansSection
        snapshot={snapshot}
        mode="loans"
        onUpdated={onUpdated}
        onError={onError}
      />
    </div>
  );
};
