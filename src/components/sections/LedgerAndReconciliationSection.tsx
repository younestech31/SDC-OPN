import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import { comptaApi } from '../../api/client.js';
import type { AccountCode, LedgerDirection, LedgerEntryDto, LedgerEntryPageDto, WorkspaceSnapshotDto } from '../../types/compta.js';
import { LABELS, formatDateFr, formatDzdCurrency, formatInteger, isolateLtr, todayIso, monthStartIso } from '../../utils/format.js';
import { AmountInput, CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';
import { selectWorkspaceIndicators } from '../../utils/workspaceIndicators.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  mode?: 'treasury' | 'reconciliation';
  navigation?: { account: AccountCode | 'all'; pendingOnly: boolean; sequence: number };
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

const PAYMENT_METHOD_OPTIONS: Array<{ value: string; label: string }> = [
  { value: '', label: 'وسيلة الدفع (اختياري)...' },
  { value: 'Cash', label: 'نقدي (Cash)' },
  { value: 'BankTransfer', label: 'تحويل بنكي (BankTransfer)' },
  { value: 'Cheque', label: 'شيك (Cheque)' },
  { value: 'CertifiedCheque', label: 'شيك مضمون (CertifiedCheque)' },
  { value: 'Card', label: 'بطاقة (Card)' },
  { value: 'Other', label: 'أخرى (Other)' },
];

const AccountLedgerPanel: React.FC<{
  title: string;
  accountCode: AccountCode;
  balanceCentimes: number | null;
  navigation?: { account: AccountCode | 'all'; pendingOnly: boolean; sequence: number };
  entries: LedgerEntryDto[];
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}> = ({ title, accountCode, balanceCentimes, navigation, entries, onUpdated, onError }) => {
  const [direction, setDirection] = useState<LedgerDirection>('Receipt');
  const [amount, setAmount] = useState('');
  const [occurredOn, setOccurredOn] = useState(todayIso());
  const [reference, setReference] = useState('');
  const [notes, setNotes] = useState('');
  const [paymentMethod, setPaymentMethod] = useState('');
  const [selectedId, setSelectedId] = useState<string>('');
  const [evidenceRef, setEvidenceRef] = useState('');
  const [busy, setBusy] = useState(false);

  // UX-04: warn before leaving with an unfinished ledger entry form.
  useUnsavedDraft({ amount, reference, notes, paymentMethod, evidenceRef, occurredOn });

  // Search & filter: date range / amount / reference
  const [filterFrom, setFilterFrom] = useState('');
  const [filterTo, setFilterTo] = useState('');
  const [filterAmount, setFilterAmount] = useState('');
  const [filterReference, setFilterReference] = useState('');
  const [statusFilter, setStatusFilter] = useState<'all' | 'PendingEvidence'>('all');

  // FIN-R05: the snapshot only carries the latest 500 entries per account while
  // the pending counter covers the whole account. "Full history" switches the
  // table to a server query so every entry (and every pending one) is reachable.
  const [fullHistory, setFullHistory] = useState(false);
  const [serverPage, setServerPage] = useState(1);
  const [serverPageData, setServerPageData] = useState<LedgerEntryPageDto | null>(null);
  const [serverBusy, setServerBusy] = useState(false);

  useEffect(() => {
    if (!navigation || navigation.account !== accountCode) return;
    setStatusFilter(navigation.pendingOnly ? 'PendingEvidence' : 'all');
    setFilterFrom(''); setFilterTo(''); setFilterAmount(''); setFilterReference('');
    setSelectedId('');
  }, [navigation, accountCode]);

  const selectedEntry = useMemo(() => entries.find((e) => e.id === selectedId) ?? null, [entries, selectedId]);

  const filteredEntries = useMemo(() => {
    const refNeedle = filterReference.trim().toLowerCase();
    const amountNeedle = filterAmount.trim();
    return entries.filter((entry) => {
      if (statusFilter === 'PendingEvidence' && entry.status !== 'PendingEvidence') return false;
      if (filterFrom && entry.occurredOn < filterFrom) return false;
      if (filterTo && entry.occurredOn > filterTo) return false;
      if (amountNeedle) {
        const normalized = amountNeedle.replace(/[\s\u00A0\u202F\u066C]/g, '').replace(',', '.');
        const entryDinars = (entry.amountCentimes / 100).toFixed(2);
        const needleDinars = Number(normalized);
        if (Number.isFinite(needleDinars) && entryDinars !== needleDinars.toFixed(2)) return false;
        if (!Number.isFinite(needleDinars) && !entryDinars.includes(normalized)) return false;
      }
      if (refNeedle) {
        const haystack = [entry.reference, entry.evidenceReference, entry.notes]
          .filter(Boolean)
          .join(' ')
          .toLowerCase();
        if (!haystack.includes(refNeedle)) return false;
      }
      return true;
    });
  }, [entries, filterFrom, filterTo, filterAmount, filterReference, statusFilter]);

  const serverQueryParams = useMemo(
    () => ({
      reference: filterReference.trim() || undefined,
      status: statusFilter === 'PendingEvidence' ? 'PendingEvidence' : undefined,
      occurredFrom: filterFrom || undefined,
      occurredTo: filterTo || undefined,
      amount: filterAmount.trim() || undefined,
    }),
    [filterReference, filterFrom, filterTo, filterAmount, statusFilter]
  );

  // Only the newest request may fill the table: paging quickly, or editing a
  // filter while a page is in flight, must not let an older reply win.
  const serverRequestSeq = useRef(0);

  // Server-backed page loader. Any failure is surfaced and leaves the previous
  // page visible rather than silently showing a partial result as complete.
  const loadServerPage = useCallback(
    async (page: number) => {
      const seq = ++serverRequestSeq.current;
      setServerBusy(true);
      try {
        const data = await comptaApi.queryLedgerEntries({
          accountCode,
          ...serverQueryParams,
          page,
          pageSize: 50,
        });
        if (seq !== serverRequestSeq.current) return;
        setServerPageData(data);
        setServerPage(data.page);
      } catch (err) {
        if (seq !== serverRequestSeq.current) return;
        onError(err instanceof Error ? err.message : 'تعذر تحميل سجل الحركات الكامل.');
      } finally {
        if (seq === serverRequestSeq.current) setServerBusy(false);
      }
    },
    [accountCode, serverQueryParams, onError]
  );

  // Filter edits are debounced: each server query is several whole-account
  // aggregates on the single gated connection, so firing one per keystroke
  // would stall ledger mutations.
  useEffect(() => {
    if (!fullHistory) return;
    const handle = setTimeout(() => {
      void loadServerPage(1);
    }, 300);
    return () => clearTimeout(handle);
  }, [fullHistory, loadServerPage]);

  const visibleEntries: LedgerEntryDto[] = fullHistory
    ? (serverPageData?.entries ?? [])
    : filteredEntries;
  const pageCount = serverPageData ? Math.max(1, Math.ceil(serverPageData.totalCount / serverPageData.pageSize)) : 1;

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.registerLedgerEntry({
        accountCode,
        direction,
        amount,
        occurredOn,
        reference,
        notes,
        paymentMethod: paymentMethod || undefined,
      });
      setAmount('');
      setReference('');
      setNotes('');
      setPaymentMethod('');
      setSelectedId(res.id);
      onUpdated(res.snapshot, `تم تسجيل حركة معلقة الإثبات في حساب ${accountCode}.`);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسجيل الحركة.');
    } finally {
      setBusy(false);
    }
  };

  const handlePost = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedEntry) return;
    setBusy(true);
    try {
      const res = await comptaApi.postLedgerEntry(selectedEntry.id, evidenceRef);
      setEvidenceRef('');
      onUpdated(res.snapshot, `تم ترحيل الحركة وإثباتها في حساب ${accountCode}.`);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر ترحيل الحركة.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2 pb-3 border-b border-[#E2E8F0]">
        <div>
          <h3 className="text-base font-bold text-[#1F2937]">{title}</h3>
          <p className="text-xs text-[#64748B]">حساب مستقل تماماً — يتطلب ترحيل الحركة برقم إثبات لتدخل في الرصيد.</p>
        </div>
        <div className="text-right sm:text-left">
          <div className="text-xs text-[#64748B]">الرصيد المرحّل المثبت</div>
          <div className="text-lg font-bold text-[#203A5C] tabular-nums">
            {balanceCentimes === null ? 'غير متاح' : <DzdAmount centimes={balanceCentimes} withCurrency />}
          </div>
        </div>
      </div>

      <form onSubmit={handleRegister} className="grid grid-cols-1 md:grid-cols-7 gap-2.5 items-end">
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">الاتجاه</label>
          <select
            value={direction}
            onChange={(e) => setDirection(e.target.value as LedgerDirection)}
            className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
          >
            <option value="Receipt">قبض (Receipt)</option>
            <option value="Disbursement">صرف (Disbursement)</option>
          </select>
        </div>
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">وسيلة الدفع</label>
          <select
            value={paymentMethod}
            onChange={(e) => setPaymentMethod(e.target.value)}
            className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
          >
            {PAYMENT_METHOD_OPTIONS.map((opt) => (
              <option key={opt.value} value={opt.value}>
                {opt.label}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">المبلغ (دج)</label>
          <AmountInput
            value={amount}
            onValueChange={setAmount}
            placeholder="1500.00"
            className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            required
          />
        </div>
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">التاريخ</label>
          <input
            type="date"
            dir="ltr"
            value={occurredOn}
            onChange={(e) => setOccurredOn(e.target.value)}
            className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
            required
          />
        </div>
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">المرجع</label>
          <input
            type="text"
            dir="auto"
            value={reference}
            onChange={(e) => setReference(e.target.value)}
            placeholder="اختياري"
            className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
          />
        </div>
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">ملاحظات</label>
          <input
            type="text"
            value={notes}
            onChange={(e) => setNotes(e.target.value)}
            placeholder="بيان الحركة..."
            className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
          />
        </div>
        <button
          type="submit"
          disabled={busy}
          className="h-9 px-3 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-50 whitespace-nowrap shrink-0"
        >
          تسجيل حركة ({accountCode})
        </button>
      </form>

      {/* Post pending entry bar */}
      <form onSubmit={handlePost} className="flex flex-wrap items-center gap-2.5 pt-2 border-t border-slate-100">
        <span className="text-xs font-semibold text-[#475569]">
          الحركة المحددة للترحيل:
          <span className="mr-1 text-[#203A5C]">
            {selectedEntry ? (
              <>
                {LABELS.direction[selectedEntry.direction]}{' '}
                <DzdAmount centimes={selectedEntry.amountCentimes} withCurrency className="font-bold" />{' '}
                ({LABELS.entryStatus[selectedEntry.status]})
              </>
            ) : (
              'اختر حركة من الجدول أدناه'
            )}
          </span>
        </span>
        <input
          type="text"
          dir="auto"
          value={evidenceRef}
          onChange={(e) => setEvidenceRef(e.target.value)}
          placeholder="مرجع الإثبات البنكي / الوصل (إجباري للترحيل)..."
          disabled={!selectedEntry || selectedEntry.status !== 'PendingEvidence'}
          className="flex-1 min-w-[220px] h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs disabled:bg-slate-50 code-input"
        />
        <button
          type="submit"
          disabled={busy || !selectedEntry || selectedEntry.status !== 'PendingEvidence' || !evidenceRef.trim()}
          className="h-9 px-4 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
        >
          إثبات وترحيل (Post)
        </button>
      </form>

      <label className="inline-flex items-center gap-2 text-xs font-semibold text-[#475569]">
        حالة الحركات
        <select value={statusFilter} onChange={(event) => { setStatusFilter(event.target.value as 'all' | 'PendingEvidence'); setSelectedId(''); }}
          className="h-8 px-2 border border-[#CBD5E1] rounded-lg bg-white">
          <option value="all">كل الحالات</option>
          <option value="PendingEvidence">بانتظار الإثبات</option>
        </select>
      </label>
      <p className="text-xs text-[#475569]">يعرض الجدول أحدث 500 حركة فقط لهذا الحساب؛ قد تشمل أعداد بانتظار الإثبات حركات أقدم غير ظاهرة هنا.</p>
      {/* Search & filter by date / amount / reference */}
      <div className="grid grid-cols-2 md:grid-cols-4 gap-2 pt-1">
        <div>
          <label className="block text-[11px] font-semibold text-[#475569] mb-1">من تاريخ</label>
          <input
            type="date"
            dir="ltr"
            value={filterFrom}
            onChange={(e) => setFilterFrom(e.target.value)}
            className="w-full h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
          />
        </div>
        <div>
          <label className="block text-[11px] font-semibold text-[#475569] mb-1">إلى تاريخ</label>
          <input
            type="date"
            dir="ltr"
            value={filterTo}
            onChange={(e) => setFilterTo(e.target.value)}
            className="w-full h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
          />
        </div>
        <div>
          <label className="block text-[11px] font-semibold text-[#475569] mb-1">المبلغ (دج)</label>
          <input
            type="text"
            dir="ltr"
            value={filterAmount}
            onChange={(e) => setFilterAmount(e.target.value)}
            placeholder="مثال: 1500.00"
            className="w-full h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input tabular-nums"
          />
        </div>
        <div>
          <label className="block text-[11px] font-semibold text-[#475569] mb-1">المرجع / الإثبات / بيان</label>
          <input
            type="text"
            dir="auto"
            value={filterReference}
            onChange={(e) => setFilterReference(e.target.value)}
            placeholder="بحث بالمرجع..."
            className="w-full h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs code-input"
          />
        </div>
      </div>

      <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] text-[#475569]">
        <div className="flex items-center gap-2">
          <label className="inline-flex items-center gap-1.5 font-semibold">
            <input
              type="checkbox"
              checked={fullHistory}
              onChange={(e) => {
                setFullHistory(e.target.checked);
                setServerPage(1);
                if (!e.target.checked) setServerPageData(null);
              }}
            />
            البحث في كامل السجل (خادم)
          </label>
          <span className="text-[#94A3B8]">
            {fullHistory
              ? 'يبحث في كامل تاريخ الحساب، لا في نافذة العرض.'
              : 'نافذة العرض: أحدث 500 حركة فقط.'}
          </span>
        </div>
        <div className="tabular-nums">
          {fullHistory && serverPageData
            ? `المطابق: ${formatInteger(serverPageData.totalCount)} — صفحة ${formatInteger(serverPageData.page)}/${formatInteger(pageCount)}`
            : `المطابق داخل النافذة: ${formatInteger(filteredEntries.length)} من أصل ${formatInteger(entries.length)} حركة معروضة`}
          {fullHistory && serverPageData && (
            <span className="mx-2 text-[#94A3B8]">
              | معلّق في الحساب كله: {formatInteger(serverPageData.totalPendingCount)}
            </span>
          )}
        </div>
        {fullHistory && (
          <div className="flex items-center gap-1">
            <button
              type="button"
              disabled={serverBusy || serverPage <= 1}
              onClick={() => void loadServerPage(serverPage - 1)}
              className="px-2 py-1 rounded border border-[#CBD5E1] bg-white text-[11px] disabled:opacity-40"
            >
              السابق
            </button>
            <button
              type="button"
              disabled={serverBusy || serverPage >= pageCount}
              onClick={() => void loadServerPage(serverPage + 1)}
              className="px-2 py-1 rounded border border-[#CBD5E1] bg-white text-[11px] disabled:opacity-40"
            >
              التالي
            </button>
          </div>
        )}
      </div>

      <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-72 overflow-y-auto">
        <table className="w-full text-xs text-right border-collapse">
          <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
            <tr>
              <th className="p-2.5 font-semibold">التاريخ</th>
              <th className="p-2.5 font-semibold">النوع</th>
              <th className="p-2.5 font-semibold">المبلغ (دج)</th>
              <th className="p-2.5 font-semibold">الرصيد السابق</th>
              <th className="p-2.5 font-semibold">الرصيد الجديد</th>
              <th className="p-2.5 font-semibold">وسيلة الدفع</th>
              <th className="p-2.5 font-semibold">الحالة</th>
              <th className="p-2.5 font-semibold">المرجع</th>
              <th className="p-2.5 font-semibold">مرجع الإثبات</th>
              <th className="p-2.5 font-semibold">ملاحظات</th>
            </tr>
          </thead>
          <tbody>
            {visibleEntries.length === 0 ? (
              <tr>
                <td colSpan={10} className="p-4 text-center text-[#64748B]">
                  {serverBusy
                    ? 'جارٍ تحميل سجل الحركات الكامل...'
                    : entries.length === 0 && !fullHistory
                      ? `لا توجد حركات مسجلة في حساب ${accountCode} بعد.`
                      : 'لا توجد حركات مطابقة لمعايير البحث.'}
                </td>
              </tr>
            ) : (
              visibleEntries.map((entry) => (
                <tr
                  key={entry.id}
                  onClick={() => setSelectedId(entry.id)}
                  className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                    selectedId === entry.id ? 'bg-blue-50/70' : ''
                  }`}
                >
                  <td className="p-2.5 tabular-nums whitespace-nowrap"><DateValue isoDate={entry.occurredOn} /></td>
                  <td className="p-2.5 font-medium">{LABELS.direction[entry.direction]}</td>
                  <td className="p-2.5 font-bold amount-cell"><DzdAmount centimes={entry.amountCentimes} /></td>
                  <td className="p-2.5 tabular-nums text-[#475569] whitespace-nowrap">
                    {entry.previousBalanceCentimes === null
                      ? <span className="text-[#94A3B8]" title="لا يوجد سياق رصيد متصل لهذه الصفحة المفلترة">—</span>
                      : <DzdAmount centimes={entry.previousBalanceCentimes} />}
                  </td>
                  <td className="p-2.5 tabular-nums font-semibold text-[#203A5C] whitespace-nowrap">
                    {entry.newBalanceCentimes === null
                      ? <span className="text-[#94A3B8]" title="لا يوجد سياق رصيد متصل لهذه الصفحة المفلترة">—</span>
                      : <DzdAmount centimes={entry.newBalanceCentimes} />}
                  </td>
                  <td className="p-2.5 whitespace-nowrap text-[#475569]">{entry.paymentMethod || '—'}</td>
                  <td
                    className={`p-2.5 font-semibold whitespace-nowrap ${
                      entry.status === 'Posted' ? 'text-emerald-700' : 'text-amber-700'
                    }`}
                  >
                    {LABELS.entryStatus[entry.status]}
                  </td>
                  <td className="p-2.5"><CodeValue value={entry.reference} /></td>
                  <td className="p-2.5"><CodeValue value={entry.evidenceReference} /></td>
                  <td className="p-2.5 text-[#475569]">{entry.notes || '—'}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
};

export const LedgerAndReconciliationSection: React.FC<Props> = ({ snapshot, mode = 'treasury', navigation, onUpdated, onError }) => {
  const [accountFilter, setAccountFilter] = useState<AccountCode | 'all'>('all');
  const accountFilterRef = useRef<HTMLSelectElement>(null);
  useEffect(() => {
    if (!navigation) return;
    setAccountFilter(navigation.account);
    if (navigation.sequence > 0 && mode === 'treasury') accountFilterRef.current?.focus();
  }, [navigation, mode]);
  const accountIndicators = selectWorkspaceIndicators(snapshot).accounts;

  // Reconciliation states
  const [recAccount, setRecAccount] = useState<AccountCode>('SDC');
  const [stmtRef, setStmtRef] = useState('');
  const [periodStart, setPeriodStart] = useState(monthStartIso());
  const [periodEnd, setPeriodEnd] = useState(todayIso());
  const [openingBal, setOpeningBal] = useState('0.00');
  const [closingBal, setClosingBal] = useState('0.00');
  const [selectedStmtId, setSelectedStmtId] = useState<string>('');

  const [lineDir, setLineDir] = useState<LedgerDirection>('Receipt');
  const [lineAmount, setLineAmount] = useState('');
  const [lineDate, setLineDate] = useState(todayIso());
  const [lineRef, setLineRef] = useState('');
  const [lineDesc, setLineDesc] = useState('');

  const [selectedLineId, setSelectedLineId] = useState<string>('');
  const [selectedMatchLedgerId, setSelectedMatchLedgerId] = useState<string>('');
  const [busy, setBusy] = useState(false);

  const accountStatements = useMemo(
    () => snapshot.statements.filter((s) => s.accountCode === recAccount),
    [snapshot.statements, recAccount]
  );

  const selectedStmt = useMemo(
    () => accountStatements.find((s) => s.id === selectedStmtId) ?? accountStatements[0] ?? null,
    [accountStatements, selectedStmtId]
  );

  const selectedLine = useMemo(
    () => selectedStmt?.lines.find((l) => l.id === selectedLineId) ?? null,
    [selectedStmt, selectedLineId]
  );

  const matchCandidates = useMemo(() => {
    if (!selectedStmt || !selectedLine || selectedLine.matchedLedgerEntryId) return [];
    const matchedIds = new Set(
      snapshot.statements.flatMap((s) => s.lines.map((l) => l.matchedLedgerEntryId).filter(Boolean) as string[])
    );
    const pool = recAccount === 'OPN' ? snapshot.opnLedgerEntries : snapshot.sdcLedgerEntries;
    return pool.filter(
      (e) =>
        e.status === 'Posted' &&
        !matchedIds.has(e.id) &&
        e.direction === selectedLine.direction &&
        e.amountCentimes === selectedLine.amountCentimes &&
        e.occurredOn >= selectedStmt.periodStart &&
        e.occurredOn <= selectedStmt.periodEnd
    );
  }, [selectedStmt, selectedLine, snapshot, recAccount]);

  const handleCreateStmt = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.createStatement({
        accountCode: recAccount,
        reference: stmtRef,
        periodStart,
        periodEnd,
        openingBalance: openingBal,
        closingBalance: closingBal,
      });
      setStmtRef('');
      setSelectedStmtId(res.id);
      onUpdated(res.snapshot, `تم إنشاء كشف الخزينة لحساب ${recAccount}.`);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إنشاء الكشف.');
    } finally {
      setBusy(false);
    }
  };

  const handleAddLine = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedStmt) return;
    setBusy(true);
    try {
      const res = await comptaApi.addStatementLine(selectedStmt.id, {
        direction: lineDir,
        amount: lineAmount,
        occurredOn: lineDate,
        reference: lineRef,
        description: lineDesc,
      });
      setLineAmount('');
      setLineRef('');
      setLineDesc('');
      onUpdated(res.snapshot, 'تمت إضافة سطر الكشف.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إضافة سطر الكشف.');
    } finally {
      setBusy(false);
    }
  };

  const handleMatch = async () => {
    if (!selectedLine || !selectedMatchLedgerId) return;
    setBusy(true);
    try {
      const res = await comptaApi.matchStatementLine(selectedLine.id, selectedMatchLedgerId);
      setSelectedMatchLedgerId('');
      onUpdated(res.snapshot, 'تمت المطابقة اليدوية 1:1 بين سطر الكشف والحركة المرحّلة.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إجراء المطابقة.');
    } finally {
      setBusy(false);
    }
  };

  if (mode === 'treasury') {
    return (
      <div className="space-y-6">
        <label className="inline-flex items-center gap-2 text-sm font-semibold text-[#475569]">
          عرض دفاتر الحسابات
          <select ref={accountFilterRef} value={accountFilter} onChange={(event) => setAccountFilter(event.target.value as AccountCode | 'all')}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg bg-white">
            <option value="all">كل الحسابات منفصلة</option>
            <option value="OPN">حساب المكتب OPN</option>
            <option value="SDC">حساب الزبائن SDC</option>
          </select>
        </label>
        <div hidden={accountFilter !== 'all' && accountFilter !== 'OPN'}><AccountLedgerPanel
          title="دفتر حساب المكتب (OPN)"
          accountCode="OPN"
          balanceCentimes={accountIndicators.OPN?.balanceCentimes ?? null}
          navigation={navigation}
          entries={snapshot.opnLedgerEntries}
          onUpdated={onUpdated}
          onError={onError}
        /></div>

        <div hidden={accountFilter !== 'all' && accountFilter !== 'SDC'}><AccountLedgerPanel
          title="دفتر حساب الزبائن (SDC)"
          accountCode="SDC"
          balanceCentimes={accountIndicators.SDC?.balanceCentimes ?? null}
          navigation={navigation}
          entries={snapshot.sdcLedgerEntries}
          onUpdated={onUpdated}
          onError={onError}
        /></div>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Section 5: Treasury Statement Reconciliation */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-3 pb-3 border-b border-[#E2E8F0]">
          <div>
            <h3 className="text-base font-bold text-[#1F2937]">مطابقة كشوف الخزينة اليدوية (OPN / SDC)</h3>
            <p className="text-xs text-[#64748B]">مطابقة صارمة 1:1 لحركات نفس الحساب ونفس الفترة وبنفس الاتجاه والمبلغ.</p>
          </div>
          <div className="flex items-center gap-2">
            <label className="text-xs font-semibold text-[#475569]">حساب المطابقة:</label>
            <select
              value={recAccount}
              onChange={(e) => {
                setRecAccount(e.target.value as AccountCode);
                setSelectedStmtId('');
                setSelectedLineId('');
              }}
              className="h-9 px-3 border border-[#CBD5E1] rounded-lg text-xs font-semibold bg-white"
            >
              <option value="OPN">حساب المكتب (OPN)</option>
              <option value="SDC">حساب الزبائن (SDC)</option>
            </select>
          </div>
        </div>

        <form onSubmit={handleCreateStmt} className="grid grid-cols-1 md:grid-cols-6 gap-2.5 items-end">
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">مرجع الكشف</label>
            <input
              type="text"
              dir="auto"
              value={stmtRef}
              onChange={(e) => setStmtRef(e.target.value)}
              placeholder="REL-2026-12"
              className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">من تاريخ</label>
            <input
              type="date"
              dir="ltr"
              value={periodStart}
              onChange={(e) => setPeriodStart(e.target.value)}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">إلى تاريخ</label>
            <input
              type="date"
              dir="ltr"
              value={periodEnd}
              onChange={(e) => setPeriodEnd(e.target.value)}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الرصيد الافتتاحي</label>
            <AmountInput
              value={openingBal}
              onValueChange={setOpeningBal}
              className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الرصيد الختامي</label>
            <AmountInput
              value={closingBal}
              onValueChange={setClosingBal}
              className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
          </div>
          <button
            type="submit"
            disabled={busy}
            className="h-9 px-3 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-50 whitespace-nowrap shrink-0"
          >
            إنشاء كشف خزينة
          </button>
        </form>

        <div className="grid grid-cols-1 lg:grid-cols-3 gap-4 pt-2">
          <div className="border border-[#E2E8F0] rounded-lg overflow-hidden">
            <div className="px-3 py-2 bg-slate-50 border-b border-[#E2E8F0] text-xs font-bold text-[#1F2937]">
              الكشوف المسجلة ({recAccount})
            </div>
            <div className="max-h-60 overflow-y-auto divide-y divide-slate-100">
              {accountStatements.length === 0 ? (
                <div className="p-4 text-xs text-center text-[#64748B]">لا توجد كشوف لهذا الحساب.</div>
              ) : (
                accountStatements.map((s) => (
                  <div
                    key={s.id}
                    onClick={() => {
                      setSelectedStmtId(s.id);
                      setSelectedLineId('');
                    }}
                    className={`p-3 text-xs cursor-pointer hover:bg-slate-50 ${
                      selectedStmt?.id === s.id ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <div className="flex justify-between font-bold text-[#1F2937]">
                      <CodeValue value={s.reference} />
                      <DzdAmount centimes={s.closingBalanceCentimes} withCurrency />
                    </div>
                    <div className="text-[#64748B] mt-1 tabular-nums">
                      <DateValue isoDate={s.periodStart} /> — <DateValue isoDate={s.periodEnd} /> | مطابق: {formatInteger(s.matchedCount)} | غير مطابق:{' '}
                      {formatInteger(s.unmatchedLineCount)}
                    </div>
                  </div>
                ))
              )}
            </div>
          </div>

          <div className="lg:col-span-2 space-y-3">
            {selectedStmt ? (
              <>
                <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 bg-slate-50 border border-[#E2E8F0] rounded-lg p-3 text-xs">
                  <div>
                    <div className="text-[#64748B]">الختام المعلن</div>
                    <div className="font-bold tabular-nums"><DzdAmount centimes={selectedStmt.closingBalanceCentimes} withCurrency /></div>
                  </div>
                  <div>
                    <div className="text-[#64748B]">الختام المحسوب من السطور</div>
                    <div className="font-bold tabular-nums"><DzdAmount centimes={selectedStmt.expectedClosingCentimes} withCurrency /></div>
                  </div>
                  <div>
                    <div className="text-[#64748B]">الفارق</div>
                    <div
                      className={`font-bold tabular-nums ${
                        selectedStmt.differenceCentimes === 0 ? 'text-emerald-700' : 'text-red-700'
                      }`}
                    >
                      <DzdAmount centimes={selectedStmt.differenceCentimes} withCurrency />
                    </div>
                  </div>
                  <div>
                    <div className="text-[#64748B]">حركات مرحّلة غير مطابقة بالفترة</div>
                    <div className="font-bold tabular-nums">{formatInteger(selectedStmt.unmatchedLedgerEntryCount)}</div>
                  </div>
                </div>

                <form onSubmit={handleAddLine} className="grid grid-cols-1 sm:grid-cols-5 gap-2 items-end">
                  <select
                    value={lineDir}
                    onChange={(e) => setLineDir(e.target.value as LedgerDirection)}
                    className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                  >
                    <option value="Receipt">قبض</option>
                    <option value="Disbursement">صرف</option>
                  </select>
                  <AmountInput
                    value={lineAmount}
                    onValueChange={setLineAmount}
                    placeholder="المبلغ..."
                    className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
                    required
                  />
                  <input
                    type="date"
                    dir="ltr"
                    value={lineDate}
                    onChange={(e) => setLineDate(e.target.value)}
                    className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
                    required
                  />
                  <input
                    type="text"
                    dir="auto"
                    value={lineRef}
                    onChange={(e) => setLineRef(e.target.value)}
                    placeholder="مرجع / وصف السطر"
                    className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
                  />
                  <button
                    type="submit"
                    disabled={busy}
                    className="h-9 px-3 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
                  >
                    إضافة سطر كشف
                  </button>
                </form>

                <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-52 overflow-y-auto">
                  <table className="w-full text-xs text-right border-collapse">
                    <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
                      <tr>
                        <th className="p-2 font-semibold">التاريخ</th>
                        <th className="p-2 font-semibold">الاتجاه</th>
                        <th className="p-2 font-semibold">المبلغ</th>
                        <th className="p-2 font-semibold">المرجع / الوصف</th>
                        <th className="p-2 font-semibold">حالة المطابقة</th>
                      </tr>
                    </thead>
                    <tbody>
                      {selectedStmt.lines.map((l) => (
                        <tr
                          key={l.id}
                          onClick={() => setSelectedLineId(l.id)}
                          className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                            selectedLine?.id === l.id ? 'bg-blue-50/70' : ''
                          }`}
                        >
                          <td className="p-2 tabular-nums whitespace-nowrap"><DateValue isoDate={l.occurredOn} /></td>
                          <td className="p-2">{LABELS.direction[l.direction]}</td>
                          <td className="p-2 font-bold amount-cell"><DzdAmount centimes={l.amountCentimes} /></td>
                          <td className="p-2">{[l.reference ? isolateLtr(l.reference) : null, l.description].filter(Boolean).join(' — ') || '—'}</td>
                          <td className={`p-2 font-semibold ${l.matchedLedgerEntryId ? 'text-emerald-700' : 'text-amber-700'}`}>
                            {l.matchedLedgerEntryId ? `مطابق (${isolateLtr(l.matchedLedgerLabel)})` : 'غير مطابق'}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                {selectedLine && !selectedLine.matchedLedgerEntryId && (
                  <div className="flex flex-wrap items-center gap-2 pt-1">
                    <select
                      value={selectedMatchLedgerId}
                      onChange={(e) => setSelectedMatchLedgerId(e.target.value)}
                      className="flex-1 min-w-[240px] h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                    >
                      <option value="">اختر حركة مرحّلة مطابقة (نفس الحساب والفترة والمبلغ والاتجاه)...</option>
                      {matchCandidates.map((c) => (
                        <option key={c.id} value={c.id}>
                          {formatDateFr(c.occurredOn)} — {formatDzdCurrency(c.amountCentimes)} — {isolateLtr(c.evidenceReference || c.reference)}
                        </option>
                      ))}
                    </select>
                    <button
                      type="button"
                      disabled={busy || !selectedMatchLedgerId}
                      onClick={handleMatch}
                      className="h-9 px-4 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
                    >
                      مطابقة يدوية 1:1
                    </button>
                  </div>
                )}
              </>
            ) : (
              <div className="border border-dashed border-[#CBD5E1] rounded-lg p-6 text-center text-xs text-[#64748B]">
                أنشئ أو اختر كشف خزينة لعرض سطوره وإجراء المطابقة اليدوية.
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
};
