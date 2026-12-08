import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Printer } from 'lucide-react';
import { comptaApi } from '../../api/client.js';
import type {
  AccountCode,
  ChequeLifecycleEventType,
  PromoterEligibilityResultDto,
  PromoterLineDecision,
  PromoterReportSnapshotDto,
  WorkspaceSnapshotDto,
} from '../../types/compta.js';
import { LABELS, formatDateFr, formatDzdCurrency, formatInteger, isolateLtr, monthStartIso, todayIso } from '../../utils/format.js';
import { AmountInput, CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';
import { PromoterReportModal } from '../PromoterReportModal.js';
import { financialMutationError } from '../../utils/financialMutationError.js';
import { isUnsettledDepositStatus } from '../../utils/workspaceIndicators.js';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import { FormField } from '../ui.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  mode: 'deposits' | 'promoter';
  navigation?: { mode: 'deposits' | 'promoter'; sequence: number } | null;
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

export const DepositsAndPromoterSection: React.FC<Props> = ({ snapshot, mode, navigation, onUpdated, onError }) => {
  const [worklistFilter, setWorklistFilter] = useState<'all' | 'actionable'>(navigation?.mode === mode ? 'actionable' : 'all');
  const worklistRef = useRef<HTMLSelectElement>(null);
  // --- Deposits & Tax & Settlement state ---
  const [depAccount, setDepAccount] = useState<AccountCode>('SDC');
  const [depFileId, setDepFileId] = useState('');
  const [depDepositorId, setDepDepositorId] = useState('');
  const [depRightsHolderId, setDepRightsHolderId] = useState('');
  const [depBeneficiaryId, setDepBeneficiaryId] = useState('');
  const [depAmount, setDepAmount] = useState('');
  const [depDate, setDepDate] = useState(todayIso());
  const [depRef, setDepRef] = useState('');
  const [depNotes, setDepNotes] = useState('');
  const [depSourceReceiptId, setDepSourceReceiptId] = useState('');
  const [selectedDepositId, setSelectedDepositId] = useState('');

  // Tax verification form
  const [taxOfficeId, setTaxOfficeId] = useState('');
  const [taxDocRef, setTaxDocRef] = useState('');
  const [taxDocDate, setTaxDocDate] = useState(todayIso());
  const [taxDebtAmount, setTaxDebtAmount] = useState('0.00');
  const [taxNotes, setTaxNotes] = useState('');

  // Settlement cheque lifecycle form
  const [selectedSettlementChequeId, setSelectedSettlementChequeId] = useState('');
  const [scNumber, setScNumber] = useState('');
  const [scDate, setScDate] = useState(todayIso());
  const [scEvidence, setScEvidence] = useState('');
  const [scNotes, setScNotes] = useState('');
  const [scLedgerId, setScLedgerId] = useState('');

  // --- Promoter Eligibility, Batches & Cheques state ---
  const [eligPromoterId, setEligPromoterId] = useState('');
  const [eligStart, setEligStart] = useState(monthStartIso());
  const [eligEnd, setEligEnd] = useState(todayIso());
  const [eligibility, setEligibility] = useState<PromoterEligibilityResultDto | null>(null);
  const eligibilityGeneration = useRef(0);
  const displayedEligibilityGeneration = useRef<number | null>(null);
  const [selectedCandidateKeys, setSelectedCandidateKeys] = useState<string[]>([]);

  const [selectedBatchId, setSelectedBatchId] = useState('');
  const [selectedLineId, setSelectedLineId] = useState('');
  const [reviewDecision, setReviewDecision] = useState<PromoterLineDecision>('Included');
  const [reviewProposed, setReviewProposed] = useState('');
  const [reviewReason, setReviewReason] = useState('');

  const [pcNumber, setPcNumber] = useState('');
  const [pcDate, setPcDate] = useState(todayIso());
  const [pcEvidence, setPcEvidence] = useState('');
  const [pcNotes, setPcNotes] = useState('');
  const [pcLedgerId, setPcLedgerId] = useState('');

  const [printReport, setPrintReport] = useState<PromoterReportSnapshotDto | null>(null);
  const [busy, setBusy] = useState(false);
  const actionInFlight = useRef(false);
  const beginAction = () => {
    if (actionInFlight.current) return false;
    actionInFlight.current = true;
    setBusy(true);
    return true;
  };
  const endAction = () => {
    actionInFlight.current = false;
    setBusy(false);
  };

  // UX-04: warn before leaving with typed-but-unsaved deposit, tax,
  // settlement, eligibility or promoter-payment input.
  useUnsavedDraft({
    depFileId, depDepositorId, depRightsHolderId, depBeneficiaryId, depAmount, depRef, depNotes, depSourceReceiptId,
    taxOfficeId, taxDocRef, taxDebtAmount, taxNotes,
    scNumber, scEvidence, scNotes, scLedgerId,
    eligPromoterId, reviewProposed, reviewReason,
    pcNumber, pcEvidence, pcNotes, pcLedgerId,
  });

  useEffect(() => {
    if (!navigation || navigation.mode !== mode) return;
    setWorklistFilter('actionable');
    setSelectedDepositId(''); setSelectedSettlementChequeId('');
    setSelectedBatchId(''); setSelectedLineId('');
    worklistRef.current?.focus();
  }, [navigation, mode]);

  const visibleDeposits = useMemo(() => worklistFilter === 'all' ? snapshot.officeDeposits
    : snapshot.officeDeposits.filter((deposit) => isUnsettledDepositStatus(deposit.status)), [snapshot.officeDeposits, worklistFilter]);
  const visibleBatches = useMemo(() => worklistFilter === 'all' ? snapshot.promoterBatches
    : snapshot.promoterBatches.filter((batch) => batch.status === 'Draft'), [snapshot.promoterBatches, worklistFilter]);

  // Available SDC source receipts for deposit (unallocated, unheld, not linked to loan cheque or another deposit)
  const unusedSdcReceiptsForDeposit = useMemo(
    () =>
      snapshot.sdcSourceReceipts.filter(
        (s) =>
          !s.linkedDepositReference &&
          !s.linkedLoanChequeNumber &&
          s.allocatedCentimes === 0 &&
          s.heldCentimes === 0
      ),
    [snapshot.sdcSourceReceipts]
  );

  const selectedDeposit = useMemo(
    () => visibleDeposits.find((d) => d.id === selectedDepositId) ?? (worklistFilter === 'all' ? visibleDeposits[0] : null) ?? null,
    [visibleDeposits, selectedDepositId, worklistFilter]
  );

  const selectedSettlementCheque = useMemo(
    () =>
      selectedDeposit?.settlement?.cheques.find((c) => c.id === selectedSettlementChequeId) ??
      selectedDeposit?.settlement?.cheques[0] ??
      null,
    [selectedDeposit, selectedSettlementChequeId]
  );

  const settlementClearCandidates = useMemo(() => {
    if (!selectedSettlementCheque) return [];
    const pool =
      selectedSettlementCheque.accountCode === 'OPN' ? snapshot.opnLedgerEntries : snapshot.sdcLedgerEntries;
    return pool.filter(
      (e) =>
        e.status === 'Posted' &&
        e.direction === 'Disbursement' &&
        e.amountCentimes === selectedSettlementCheque.amountCentimes
    );
  }, [selectedSettlementCheque, snapshot]);

  const selectedBatch = useMemo(
    () => visibleBatches.find((b) => b.id === selectedBatchId) ?? (worklistFilter === 'all' ? visibleBatches[0] : null) ?? null,
    [visibleBatches, selectedBatchId, worklistFilter]
  );

  const selectedBatchLine = useMemo(
    () => selectedBatch?.lines.find((l) => l.id === selectedLineId) ?? null,
    [selectedBatch, selectedLineId]
  );

  const promoterClearCandidates = useMemo(() => {
    if (!selectedBatch?.cheque) return [];
    const amt = selectedBatch.cheque.amountCentimes;
    return snapshot.sdcLedgerEntries.filter(
      (e) => e.status === 'Posted' && e.direction === 'Disbursement' && e.amountCentimes === amt
    );
  }, [selectedBatch, snapshot.sdcLedgerEntries]);

  // --- Handlers: Deposits ---
  const handleRecordDeposit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!beginAction()) return;
    try {
      const res = await comptaApi.recordDeposit({
        accountCode: depAccount,
        officeFileId: depFileId,
        depositorPartyId: depDepositorId,
        rightsHolderPartyId: depRightsHolderId,
        beneficiaryPartyId: depBeneficiaryId,
        originalAmount: depAmount,
        occurredOn: depDate,
        reference: depRef,
        notes: depNotes,
        sourceLedgerEntryId: depAccount === 'SDC' ? depSourceReceiptId : '',
      });
      setDepAmount('');
      setDepRef('');
      setDepNotes('');
      setDepSourceReceiptId('');
      setSelectedDepositId(res.id);
      onUpdated(res.snapshot, 'تم تسجيل الوديعة بانتظار التحقق الجبائي.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر تسجيل الوديعة.'));
    } finally {
      endAction();
    }
  };

  const handleVerifyTax = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedDeposit) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.verifyDepositTax(selectedDeposit.id, {
        taxOfficePartyId: taxOfficeId,
        documentReference: taxDocRef,
        documentDate: taxDocDate,
        documentedDebtAmount: taxDebtAmount,
        notes: taxNotes,
      });
      setTaxDocRef('');
      setTaxNotes('');
      onUpdated(res.snapshot, 'تم توثيق التحقق الجبائي للوديعة.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر توثيق التحقق الجبائي.'));
    } finally {
      endAction();
    }
  };

  const handlePrepareSettlement = async () => {
    if (!selectedDeposit) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.prepareSettlement(selectedDeposit.id);
      onUpdated(res.snapshot, 'تم تحضير تسوية الوديعة وتوليد شيكاتها المستحقة.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر تحضير تسوية الوديعة.'));
    } finally {
      endAction();
    }
  };

  const handleSettlementChequeEvent = async (eventType: ChequeLifecycleEventType) => {
    if (!selectedSettlementCheque) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.recordSettlementChequeEvent(selectedSettlementCheque.id, {
        eventType,
        chequeNumber: scNumber,
        chequeDate: scDate,
        evidenceReference: scEvidence,
        notes: scNotes,
        treasuryLedgerEntryId: eventType === 'Cleared' ? scLedgerId : '',
      });
      setScEvidence('');
      setScNotes('');
      onUpdated(res.snapshot, `تم تسجيل حدث شيك التسوية: ${LABELS.chequeLifecycle[eventType]}`);
    } catch (err) {
      onError(financialMutationError(err, 'تعذر تحديث دورة شيك التسوية.'));
    } finally {
      endAction();
    }
  };

  // --- Handlers: Promoter Batches ---
  // Criteria edits invalidate both the displayed result and any in-flight read.
  const invalidateEligibility = () => {
    eligibilityGeneration.current += 1;
    displayedEligibilityGeneration.current = null;
    setEligibility(null);
    setSelectedCandidateKeys([]);
  };

  const handleExtractEligibility = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!eligPromoterId) return;
    if (!beginAction()) return;
    invalidateEligibility();
    const generation = eligibilityGeneration.current;
    const criteria = { promoterPartyId: eligPromoterId, periodStart: eligStart, periodEnd: eligEnd };
    try {
      const res = await comptaApi.extractPromoterEligibility(criteria);
      if (generation !== eligibilityGeneration.current) return;
      if (!res.eligibility || res.eligibility.promoterPartyId !== criteria.promoterPartyId ||
          res.eligibility.periodStart !== criteria.periodStart || res.eligibility.periodEnd !== criteria.periodEnd ||
          !Array.isArray(res.eligibility.eligibleItems) || !Array.isArray(res.eligibility.blockedItems)) {
        throw new Error('تعذر تأكيد مطابقة نتائج الأهلية للمرقي والفترة المحددين.');
      }
      displayedEligibilityGeneration.current = generation;
      setEligibility(res.eligibility);
      setSelectedCandidateKeys(res.eligibility.eligibleItems.map((c) => c.candidateKey));
    } catch (err) {
      if (generation === eligibilityGeneration.current)
        onError(err instanceof Error ? err.message : 'تعذر استخراج أهلية المرقي.');
    } finally {
      endAction();
    }
  };

  const handleCreateDraftBatch = async () => {
    if (!eligibility || displayedEligibilityGeneration.current !== eligibilityGeneration.current ||
        eligibility.promoterPartyId !== eligPromoterId || eligibility.periodStart !== eligStart ||
        eligibility.periodEnd !== eligEnd || selectedCandidateKeys.length === 0) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.createPromoterBatch({
        promoterPartyId: eligibility.promoterPartyId,
        periodStart: eligibility.periodStart,
        periodEnd: eligibility.periodEnd,
        selectedCandidateKeys,
      });
      setSelectedBatchId(res.id);
      setEligibility(null);
      setSelectedCandidateKeys([]);
      onUpdated(res.snapshot, 'تم إنشاء مسودة دفعة المرقي بنجاح.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر إنشاء مسودة الدفعة.'));
    } finally {
      endAction();
    }
  };

  const handleReviewLine = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedBatch || !selectedBatchLine) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.reviewPromoterBatchLine(selectedBatch.id, {
        lineId: selectedBatchLine.id,
        lineKind: selectedBatchLine.lineKind,
        decision: reviewDecision,
        proposedAmount: selectedBatchLine.lineKind === 'Allocation' ? reviewProposed : undefined,
        reason: reviewReason || undefined,
      });
      setReviewReason('');
      onUpdated(res.snapshot, 'تم حفظ قرار مراجعة السطر وتحديث سجل المراجعة.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر مراجعة السطر.'));
    } finally {
      endAction();
    }
  };

  const handleApproveBatch = async () => {
    if (!selectedBatch) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.approvePromoterBatch(selectedBatch.id);
      onUpdated(res.snapshot, 'تم اعتماد الدفعة وحجز المبالغ بشكل نهائي.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر اعتماد الدفعة.'));
    } finally {
      endAction();
    }
  };

  const handleCancelBatch = async () => {
    if (!selectedBatch) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.cancelPromoterBatch(selectedBatch.id);
      onUpdated(res.snapshot, 'تم إلغاء مسودة الدفعة.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر إلغاء المسودة.'));
    } finally {
      endAction();
    }
  };

  const handleIssuePromoterCheque = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedBatch) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.issuePromoterCheque(selectedBatch.id, {
        chequeNumber: pcNumber,
        chequeDate: pcDate,
      });
      setPcNumber('');
      onUpdated(res.snapshot, 'تم إصدار شيك المرقي الوحيد من حساب SDC بنجاح.');
    } catch (err) {
      onError(financialMutationError(err, 'تعذر إصدار شيك المرقي.'));
    } finally {
      endAction();
    }
  };

  const handlePromoterChequeEvent = async (eventType: Exclude<ChequeLifecycleEventType, 'Issued'>) => {
    if (!selectedBatch?.cheque) return;
    if (!beginAction()) return;
    try {
      const res = await comptaApi.recordPromoterChequeEvent(selectedBatch.cheque.id, {
        eventType,
        evidenceReference: pcEvidence || undefined,
        notes: pcNotes || undefined,
        treasuryLedgerEntryId: eventType === 'Cleared' ? pcLedgerId : undefined,
      });
      setPcEvidence('');
      setPcNotes('');
      onUpdated(res.snapshot, `تم تحديث دورة شيك المرقي إلى: ${LABELS.chequeLifecycle[eventType]}`);
    } catch (err) {
      onError(financialMutationError(err, 'تعذر تحديث دورة شيك المرقي.'));
    } finally {
      endAction();
    }
  };

  const handleOpenReport = async (batchId: string) => {
    if (!beginAction()) return;
    try {
      const res = await comptaApi.getPromoterReport(batchId);
      setPrintReport(res.report);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تحميل التقرير المعتمد.');
    } finally {
      endAction();
    }
  };

  if (mode === 'deposits') {
    return (
      <div className="space-y-6">
        {/* Section 8: Office Deposits & Tax Verification */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
          <div className="pb-3 border-b border-[#E2E8F0]">
            <h3 className="text-base font-bold text-[#1F2937]">ودائع المكتب والتحقق الجبائي</h3>
            <p className="text-xs text-[#64748B]">
              تسجيل وديعة SDC يتطلب قيد قبض SDC مرحّلاً ومطابقاً للمبلغ وغير مستخدم في التخصيص؛ ويُمنع تحضير التسوية قبل التحقق الجبائي.
            </p>
          </div>

          <form onSubmit={handleRecordDeposit} className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-2.5">
            <select
              value={depAccount}
              onChange={(e) => {
                setDepAccount(e.target.value as AccountCode);
                setDepSourceReceiptId('');
              }}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="SDC">حساب الزبائن (SDC)</option>
              <option value="OPN">حساب المكتب (OPN)</option>
            </select>

            <select
              value={depFileId}
              onChange={(e) => setDepFileId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">ملف التوثيق...</option>
              {snapshot.officeFiles.map((f) => (
                <option key={f.id} value={f.id}>
                  {isolateLtr(f.reference)} — {f.title}
                </option>
              ))}
            </select>

            <select
              value={depDepositorId}
              onChange={(e) => setDepDepositorId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">المودِع...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            <select
              value={depRightsHolderId}
              onChange={(e) => setDepRightsHolderId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">صاحب الحق (البائع/المرقي)...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            <select
              value={depBeneficiaryId}
              onChange={(e) => setDepBeneficiaryId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">المستفيد (اختياري)...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            {depAccount === 'SDC' && (
              <select
                value={depSourceReceiptId}
                onChange={(e) => {
                  setDepSourceReceiptId(e.target.value);
                  const found = unusedSdcReceiptsForDeposit.find((s) => s.id === e.target.value);
                  if (found) setDepAmount((found.amountCentimes / 100).toFixed(2));
                }}
                className="lg:col-span-2 h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                required
              >
                <option value="">قيد قبض SDC المصدري (إجباري للودائع في SDC)...</option>
                {unusedSdcReceiptsForDeposit.map((r) => (
                  <option key={r.id} value={r.id}>
                    {isolateLtr(r.reference || r.evidenceReference)} — {formatDzdCurrency(r.amountCentimes)} ({formatDateFr(r.occurredOn)})
                  </option>
                ))}
              </select>
            )}

            <AmountInput
              value={depAmount}
              onValueChange={setDepAmount}
              placeholder="المبلغ الأصلي (دج)"
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
            <input
              type="date"
              dir="ltr"
              value={depDate}
              onChange={(e) => setDepDate(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
            <input
              type="text"
              dir="auto"
              value={depRef}
              onChange={(e) => setDepRef(e.target.value)}
              placeholder="مرجع الوديعة..."
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
              required
            />
            <button
              type="submit"
              disabled={busy}
              className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
            >
              تسجيل الوديعة
            </button>
          </form>

          <label className="inline-flex items-center gap-2 text-xs font-semibold text-[#475569]">
            تصفية الودائع
            <select ref={worklistRef} value={worklistFilter} onChange={(event) => {
              setWorklistFilter(event.target.value as 'all' | 'actionable');
              setSelectedDepositId(''); setSelectedSettlementChequeId('');
            }} className="h-8 px-2 border border-[#CBD5E1] rounded-lg bg-white">
              <option value="all">كل الودائع</option>
              <option value="actionable">غير المسوّاة</option>
            </select>
          </label>
          {worklistFilter === 'actionable' && <p className="text-xs text-[#475569]">اختر وديعة من النتائج لعرض إجراءاتها.</p>}
          <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-52 overflow-y-auto">
            <table className="w-full text-xs text-right border-collapse">
              <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
                <tr>
                  <th className="p-2 font-semibold">المرجع</th>
                  <th className="p-2 font-semibold">الحساب</th>
                  <th className="p-2 font-semibold">الملف</th>
                  <th className="p-2 font-semibold">صاحب الحق</th>
                  <th className="p-2 font-semibold">الأصل (دج)</th>
                  <th className="p-2 font-semibold">الضريبة الموثقة</th>
                  <th className="p-2 font-semibold">الصافي</th>
                  <th className="p-2 font-semibold">الحالة</th>
                </tr>
              </thead>
              <tbody>
                {visibleDeposits.length === 0 && <tr><td colSpan={8} className="p-4 text-center text-[#64748B]">لا توجد ودائع مطابقة للمرشح.</td></tr>}
                {visibleDeposits.map((d) => (
                  <tr
                    key={d.id}
                    onClick={() => setSelectedDepositId(d.id)}
                    className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                      selectedDeposit?.id === d.id ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <td className="p-2 font-bold"><button type="button" onClick={() => { setSelectedDepositId(d.id); setSelectedSettlementChequeId(''); }}
                      aria-label={`اختيار الوديعة ${d.reference}`} aria-pressed={selectedDeposit?.id === d.id}
                      className="underline rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]"><CodeValue value={d.reference} /></button></td>
                    <td className="p-2"><CodeValue value={d.accountCode} /></td>
                    <td className="p-2"><CodeValue value={d.officeFileReference} /></td>
                    <td className="p-2">{d.rightsHolderName}</td>
                    <td className="p-2 font-bold amount-cell"><DzdAmount centimes={d.originalAmountCentimes} /></td>
                    <td className="p-2 amount-cell">
                      {d.taxVerification ? <DzdAmount centimes={d.taxVerification.documentedDebtAmountCentimes} /> : '—'}
                    </td>
                    <td className="p-2 font-bold text-[#203A5C] amount-cell">
                      {d.settlement ? (
                        <DzdAmount centimes={d.settlement.netAmountCentimes} />
                      ) : d.taxVerification ? (
                        <DzdAmount centimes={d.originalAmountCentimes - d.taxVerification.documentedDebtAmountCentimes} />
                      ) : (
                        '—'
                      )}
                    </td>
                    <td className="p-2 font-semibold">{LABELS.depositStatus[d.status]}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        {/* Section 9: Tax Verification & Settlement Cheques */}
        {selectedDeposit && (
          <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-2 pb-3 border-b border-[#E2E8F0]">
              <div>
                <h3 className="text-base font-bold text-[#1F2937]">
                  توثيق الوضعية الجبائية وتسوية الوديعة (<CodeValue value={selectedDeposit.reference} />)
                </h3>
                <p className="text-xs text-[#64748B]">
                  الحالة: {LABELS.depositStatus[selectedDeposit.status]} | الأصل:{' '}
                  <DzdAmount centimes={selectedDeposit.originalAmountCentimes} withCurrency className="font-semibold text-[#1F2937]" />
                </p>
              </div>
              {selectedDeposit.status === 'TaxVerified' && (
                <button
                  type="button"
                  disabled={busy}
                  onClick={handlePrepareSettlement}
                  className="h-9 px-4 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold whitespace-nowrap shrink-0"
                >
                  تحضير التسوية وشيكات الصرف
                </button>
              )}
            </div>

            {selectedDeposit.status === 'PendingTaxVerification' && (
              <form onSubmit={handleVerifyTax} className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-6 gap-2.5 items-end">
                <select
                  value={taxOfficeId}
                  onChange={(e) => setTaxOfficeId(e.target.value)}
                  className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                  required
                >
                  <option value="">قباضة الضرائب...</option>
                  {snapshot.parties.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.displayName}
                    </option>
                  ))}
                </select>
                <input
                  type="text"
                  dir="auto"
                  value={taxDocRef}
                  onChange={(e) => setTaxDocRef(e.target.value)}
                  placeholder="مرجع الشهادة الجبائية..."
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
                  required
                />
                <input
                  type="date"
                  dir="ltr"
                  value={taxDocDate}
                  onChange={(e) => setTaxDocDate(e.target.value)}
                  className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
                  required
                />
                <AmountInput
                  value={taxDebtAmount}
                  onValueChange={setTaxDebtAmount}
                  placeholder="الدين الضريبي (0.00 = معفى)"
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
                  required
                />
                <input
                  type="text"
                  value={taxNotes}
                  onChange={(e) => setTaxNotes(e.target.value)}
                  placeholder="ملاحظات..."
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
                />
                <button
                  type="submit"
                  disabled={busy}
                  className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
                >
                  تأكيد التحقق الجبائي
                </button>
              </form>
            )}

            {selectedDeposit.settlement && (
              <div className="space-y-3">
                <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg">
                  <table className="w-full text-xs text-right border-collapse">
                    <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
                      <tr>
                        <th className="p-2 font-semibold">نوع الشيك</th>
                        <th className="p-2 font-semibold">المستفيد</th>
                        <th className="p-2 font-semibold">المبلغ (دج)</th>
                        <th className="p-2 font-semibold">الحالة</th>
                        <th className="p-2 font-semibold">وضع التجميع</th>
                      </tr>
                    </thead>
                    <tbody>
                      {selectedDeposit.settlement.cheques.map((ch) => (
                        <tr
                          key={ch.id}
                          onClick={() => setSelectedSettlementChequeId(ch.id)}
                          className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                            selectedSettlementCheque?.id === ch.id ? 'bg-blue-50/70' : ''
                          }`}
                        >
                          <td className="p-2 font-bold">{ch.chequeType === 'Tax' ? 'شيك الضرائب' : 'شيك الصافي'}</td>
                          <td className="p-2">{ch.payeeName}</td>
                          <td className="p-2 font-bold amount-cell"><DzdAmount centimes={ch.amountCentimes} /></td>
                          <td className="p-2 font-semibold">
                            {LABELS.chequeLifecycle[ch.currentStatus as keyof typeof LABELS.chequeLifecycle] ?? ch.currentStatus}
                          </td>
                          <td className="p-2 text-[#475569]">
                            {ch.isBatchConsolidated ? 'محجوز/مدفوع ضمن دفعة مرقٍ (لا يُصرف منفرداً)' : 'تسيير فردي'}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                {selectedSettlementCheque && !selectedSettlementCheque.isBatchConsolidated && (
                  <div className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-2.5 bg-slate-50/50">
                    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-2">
                      <input
                        type="text"
                        dir="auto"
                        value={scNumber}
                        onChange={(e) => setScNumber(e.target.value)}
                        placeholder="رقم الشيك (عند الإصدار)"
                        className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white code-input"
                      />
                      <input
                        type="date"
                        dir="ltr"
                        value={scDate}
                        onChange={(e) => setScDate(e.target.value)}
                        className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white ltr-input"
                      />
                      <input
                        type="text"
                        dir="auto"
                        value={scEvidence}
                        onChange={(e) => setScEvidence(e.target.value)}
                        placeholder="مرجع إثبات التسليم/الصرف"
                        className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white code-input"
                      />
                      <input
                        type="text"
                        value={scNotes}
                        onChange={(e) => setScNotes(e.target.value)}
                        placeholder="سبب الإرجاع/الرفض/الإلغاء"
                        className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                      />
                      <select
                        value={scLedgerId}
                        onChange={(e) => setScLedgerId(e.target.value)}
                        className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                      >
                        <option value="">قيد الصرف المرحّل (للمقاصة)...</option>
                        {settlementClearCandidates.map((e) => (
                          <option key={e.id} value={e.id}>
                            {isolateLtr(e.evidenceReference || e.reference)} — {formatDzdCurrency(e.amountCentimes)}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div className="flex flex-wrap gap-2">
                      <button
                        type="button"
                        disabled={busy || !['Prepared', 'Returned', 'Rejected'].includes(selectedSettlementCheque.currentStatus)}
                        onClick={() => handleSettlementChequeEvent('Issued')}
                        className="h-8 px-3 rounded-lg bg-[#203A5C] text-white text-xs font-semibold disabled:opacity-40"
                      >
                        إصدار
                      </button>
                      <button
                        type="button"
                        disabled={busy || selectedSettlementCheque.currentStatus !== 'Issued'}
                        onClick={() => handleSettlementChequeEvent('Delivered')}
                        className="h-8 px-3 rounded-lg bg-[#203A5C] text-white text-xs font-semibold disabled:opacity-40"
                      >
                        تسليم
                      </button>
                      <button
                        type="button"
                        disabled={busy || selectedSettlementCheque.currentStatus !== 'Delivered' || !scLedgerId}
                        onClick={() => handleSettlementChequeEvent('Cleared')}
                        className="h-8 px-3 rounded-lg bg-emerald-700 text-white text-xs font-semibold disabled:opacity-40"
                      >
                        تأكيد الصرف
                      </button>
                      <button
                        type="button"
                        disabled={busy || !['Issued', 'Delivered'].includes(selectedSettlementCheque.currentStatus)}
                        onClick={() => handleSettlementChequeEvent('Returned')}
                        className="h-8 px-3 rounded-lg border border-amber-600 text-amber-800 text-xs font-semibold disabled:opacity-40"
                      >
                        إرجاع
                      </button>
                      <button
                        type="button"
                        disabled={busy || !['Issued', 'Delivered'].includes(selectedSettlementCheque.currentStatus)}
                        onClick={() => handleSettlementChequeEvent('Rejected')}
                        className="h-8 px-3 rounded-lg border border-red-600 text-red-700 text-xs font-semibold disabled:opacity-40"
                      >
                        رفض
                      </button>
                      <button
                        type="button"
                        disabled={busy || selectedSettlementCheque.currentStatus !== 'Issued'}
                        onClick={() => handleSettlementChequeEvent('Cancelled')}
                        className="h-8 px-3 rounded-lg border border-slate-400 text-slate-700 text-xs font-semibold disabled:opacity-40"
                      >
                        إلغاء
                      </button>
                    </div>
                  </div>
                )}
              </div>
            )}
          </div>
        )}
      </div>
    );
  }

  // --- PROMOTER MODE (Sections 10, 11, 12) ---
  return (
    <div className="space-y-6">
      {printReport && <PromoterReportModal report={printReport} onClose={() => setPrintReport(null)} />}

      {/* Section 10: Promoter Eligibility Extraction */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">استخراج مستحقات المرقّي العقاري (الأهلية الدورية)</h3>
          <p className="text-xs text-[#64748B]">
            يستخرج التخصيصات المحصلة من الزبائن والقروض البنكية المحصلة، وصافي الودائع الموثقة غير المصروفة منفردة، ويحجب ما لم يُحصّل بعد.
          </p>
        </div>

        <form onSubmit={handleExtractEligibility} className="grid grid-cols-1 sm:grid-cols-4 gap-2.5 items-end">
          <FormField label="المرقي العقاري" htmlFor="elig-promoter" required>
            <select
              value={eligPromoterId}
              onChange={(e) => { invalidateEligibility(); setEligPromoterId(e.target.value); }}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">اختر المرقي...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>
          </FormField>
          <FormField label="من تاريخ" htmlFor="elig-start" required>
            <input
              type="date"
              dir="ltr"
              value={eligStart}
              onChange={(e) => { invalidateEligibility(); setEligStart(e.target.value); }}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
          </FormField>
          <FormField label="إلى تاريخ" htmlFor="elig-end" required>
            <input
              type="date"
              dir="ltr"
              value={eligEnd}
              onChange={(e) => { invalidateEligibility(); setEligEnd(e.target.value); }}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
          </FormField>
          <button
            type="submit"
            disabled={busy}
            className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
          >
            استخراج الأهلية
          </button>
        </form>

        {eligibility && (
          <div className="space-y-4 pt-2">
            <div className="flex flex-wrap items-center justify-between gap-2 bg-slate-50 border border-[#E2E8F0] rounded-lg p-3 text-xs">
              <div>
                <strong>المؤهل للدفع ({eligibility.promoterName}):</strong>{' '}
                <DzdAmount centimes={eligibility.totalEligibleCentimes} withCurrency className="font-bold text-[#203A5C]" />{' '}
                ({formatInteger(eligibility.eligibleItems.length)} بنداً مؤهلاً | {formatInteger(eligibility.blockedItems.length)} بنداً محجوباً)
              </div>
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setSelectedCandidateKeys(eligibility.eligibleItems.map((i) => i.candidateKey))}
                  className="px-2.5 py-1.5 rounded border border-[#CBD5E1] bg-white text-xs font-semibold"
                >
                  تحديد الكل
                </button>
                <button
                  type="button"
                  onClick={() => setSelectedCandidateKeys([])}
                  className="px-2.5 py-1.5 rounded border border-[#CBD5E1] bg-white text-xs font-semibold"
                >
                  مسح التحديد
                </button>
                <button
                  type="button"
                  disabled={busy || selectedCandidateKeys.length === 0}
                  onClick={handleCreateDraftBatch}
                  className="px-4 py-1.5 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold disabled:opacity-40"
                >
                  إنشاء مسودة دفعة ({formatInteger(selectedCandidateKeys.length)})
                </button>
              </div>
            </div>

            <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg">
              <table className="w-full text-xs text-right border-collapse">
                <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
                  <tr>
                    <th className="p-2 w-8">اختيار</th>
                    <th className="p-2 font-semibold">المصدر</th>
                    <th className="p-2 font-semibold">الزبون / المودع</th>
                    <th className="p-2 font-semibold">الملف</th>
                    <th className="p-2 font-semibold">المرجع</th>
                    <th className="p-2 font-semibold">الأصل</th>
                    <th className="p-2 font-semibold">المتاح للدفع (دج)</th>
                  </tr>
                </thead>
                <tbody>
                  {eligibility.eligibleItems.map((item) => {
                    const checked = selectedCandidateKeys.includes(item.candidateKey);
                    return (
                      <tr key={item.candidateKey} className="border-b border-slate-100">
                        <td className="p-2 text-center">
                          <input
                            type="checkbox"
                            aria-label={`اختيار مستحق ${item.clientName || item.fundingPartyName || 'غير مسمى'} — ${item.officeFileReference} — ${item.fundingReference || item.sourceReference}`}
                            checked={checked}
                            onChange={(e) =>
                              setSelectedCandidateKeys((prev) =>
                                e.target.checked
                                  ? [...prev, item.candidateKey]
                                  : prev.filter((k) => k !== item.candidateKey)
                              )
                            }
                          />
                        </td>
                        <td className="p-2 font-semibold">{LABELS.sourceType[item.sourceType]}</td>
                        <td className="p-2">{item.clientName ?? item.fundingPartyName ?? '—'}</td>
                        <td className="p-2"><CodeValue value={item.officeFileReference} /></td>
                        <td className="p-2"><CodeValue value={item.fundingReference || item.sourceReference} /></td>
                        <td className="p-2 amount-cell"><DzdAmount centimes={item.sourceAmountCentimes} /></td>
                        <td className="p-2 font-bold text-emerald-700 amount-cell">
                          <DzdAmount centimes={item.availableAmountCentimes} />
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            {eligibility.blockedItems.length > 0 && (
              <div className="border border-amber-200 bg-amber-50/70 rounded-lg p-3 space-y-1.5">
                <h4 className="text-xs font-bold text-amber-900">عناصر محجوبة / مستبعدة تلقائياً وسبب الحجب:</h4>
                {eligibility.blockedItems.map((b, idx) => (
                  <div key={idx} className="text-xs text-amber-950 flex flex-wrap items-baseline gap-2">
                    <span className="font-semibold">
                      [{b.kind} — <CodeValue value={b.reference} /> (<DzdAmount centimes={b.amountCentimes} withCurrency />)]:
                    </span>
                    <span>{b.reason}</span>
                  </div>
                ))}
              </div>
            )}
          </div>
        )}
      </div>

      {/* Sections 11 & 12: Batches, Review, Approval, Single Cheque & Print */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-5">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">دفعات المرقّين، مراجعة المسودات، الشيك الواحد والطباعة</h3>
          <p className="text-xs text-[#64748B]">
            مراجعة الأسطر بالمسودة بأسباب موثقة، اعتماد الدفعة وحجز الأرصدة، إصدار شيك SDC وحيد وطباعة الكشف التفصيلي المعتمد.
          </p>
        </div>

        <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
          <div className="border border-[#E2E8F0] rounded-lg overflow-hidden">
            <div className="px-3 py-2 bg-slate-50 border-b border-[#E2E8F0] text-xs font-bold">سجل دفعات المرقّين</div>
            <label className="flex items-center gap-2 px-3 py-2 text-xs font-semibold text-[#475569]">
              تصفية الدفعات
              <select ref={worklistRef} value={worklistFilter} onChange={(event) => {
                setWorklistFilter(event.target.value as 'all' | 'actionable');
                setSelectedBatchId(''); setSelectedLineId('');
              }} className="h-8 px-2 border border-[#CBD5E1] rounded-lg bg-white">
                <option value="all">كل الدفعات</option>
                <option value="actionable">المسودات فقط</option>
              </select>
            </label>
            {worklistFilter === 'actionable' && <p className="px-3 pb-2 text-xs text-[#475569]">اختر مسودة من النتائج لعرض إجراءاتها.</p>}
            <div className="max-h-72 overflow-y-auto divide-y divide-slate-100">
              {visibleBatches.length === 0 ? (
                <div className="p-4 text-xs text-center text-[#64748B]">لا توجد دفعات مطابقة للمرشح.</div>
              ) : (
                visibleBatches.map((b) => (
                  <button
                    key={b.id}
                    type="button"
                    aria-pressed={selectedBatch?.id === b.id}
                    onClick={() => {
                      setSelectedBatchId(b.id);
                      setSelectedLineId('');
                    }}
                    className={`w-full text-right p-3 text-xs cursor-pointer hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-[#203A5C] ${
                      selectedBatch?.id === b.id ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <div className="flex justify-between font-bold text-[#1F2937]">
                      <span>{b.promoterName}</span>
                      <DzdAmount centimes={b.totalAmountCentimes} withCurrency />
                    </div>
                    <div className="flex justify-between text-[#64748B] mt-1">
                      <span className="tabular-nums">
                        <DateValue isoDate={b.periodStart} /> — <DateValue isoDate={b.periodEnd} />
                      </span>
                      <span className="font-semibold text-[#203A5C]">{LABELS.batchStatus[b.status]}</span>
                    </div>
                    {b.cheque && (
                      <div className="text-[11px] text-emerald-700 mt-1">
                        شيك <CodeValue value={`#${b.cheque.chequeNumber}`} className="font-semibold" /> ({LABELS.chequeLifecycle[b.cheque.currentStatus]})
                      </div>
                    )}
                  </button>
                ))
              )}
            </div>
          </div>

          <div className="lg:col-span-2 space-y-4">
            {selectedBatch ? (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2 bg-slate-50 border border-[#E2E8F0] rounded-lg p-3 text-xs">
                  <div>
                    <div className="font-bold text-sm text-[#1F2937]">
                      {selectedBatch.promoterName} — {LABELS.batchStatus[selectedBatch.status]}
                    </div>
                    <div className="text-[#64748B] tabular-nums">
                      إجمالي الدفعة:{' '}
                      <DzdAmount centimes={selectedBatch.totalAmountCentimes} withCurrency className="font-bold text-[#203A5C]" />
                    </div>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    {selectedBatch.status === 'Draft' && (
                      <>
                        <button
                          type="button"
                          disabled={busy}
                          onClick={handleApproveBatch}
                          className="h-8 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold"
                        >
                          اعتماد الدفعة وحجز المبالغ
                        </button>
                        <button
                          type="button"
                          disabled={busy}
                          onClick={handleCancelBatch}
                          className="h-8 px-3 rounded-lg border border-red-600 text-red-700 text-xs font-semibold"
                        >
                          إلغاء المسودة
                        </button>
                      </>
                    )}
                    {selectedBatch.status === 'Approved' && selectedBatch.cheque && (
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => handleOpenReport(selectedBatch.id)}
                        className="inline-flex items-center gap-1.5 h-8 px-4 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold"
                      >
                        <Printer className="w-3.5 h-3.5" />
                        <span>معاينة وطباعة التقرير المعتمد</span>
                      </button>
                    )}
                  </div>
                </div>

                {/* Batch Lines */}
                <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-56 overflow-y-auto">
                  <table className="w-full text-xs text-right border-collapse">
                    <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
                      <tr>
                        <th className="p-2 font-semibold">النوع</th>
                        <th className="p-2 font-semibold">الزبون / المصدر</th>
                        <th className="p-2 font-semibold">الملف</th>
                        <th className="p-2 font-semibold">المتاح</th>
                        <th className="p-2 font-semibold">المقترح</th>
                        <th className="p-2 font-semibold">القرار</th>
                        <th className="p-2 font-semibold">السبب</th>
                      </tr>
                    </thead>
                    <tbody>
                      {selectedBatch.lines.map((line) => (
                        <tr
                          key={line.id}
                          className={`border-b border-slate-100 hover:bg-slate-50 ${
                            selectedBatchLine?.id === line.id ? 'bg-blue-50/70' : ''
                          }`}
                        >
                          <td className="p-2 font-medium">
                            <button type="button" aria-pressed={selectedBatchLine?.id === line.id}
                              aria-label={`اختيار سطر ${line.lineKind === 'DepositNet' ? 'صافي وديعة' : 'تخصيص زبون'} — ${line.clientName || line.sourceReference} — ${line.officeFileReference}`}
                              onClick={() => {
                                setSelectedLineId(line.id);
                                setReviewDecision(line.decision);
                                setReviewProposed((line.proposedAmountCentimes / 100).toFixed(2));
                                setReviewReason(line.reviewReason ?? '');
                              }}
                              className="underline rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]">
                              {line.lineKind === 'DepositNet' ? 'صافي وديعة' : 'تخصيص زبون'}
                            </button>
                          </td>
                          <td className="p-2">{line.clientName ?? <CodeValue value={line.sourceReference} />}</td>
                          <td className="p-2"><CodeValue value={line.officeFileReference} /></td>
                          <td className="p-2 amount-cell"><DzdAmount centimes={line.availableAtDraftCentimes} /></td>
                          <td className="p-2 font-bold amount-cell"><DzdAmount centimes={line.proposedAmountCentimes} /></td>
                          <td className="p-2 font-semibold">{LABELS.batchDecision[line.decision]}</td>
                          <td className="p-2 text-[#475569]">{line.reviewReason || '—'}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                {/* Line Review Controls (Draft only) */}
                {selectedBatch.status === 'Draft' && selectedBatchLine && (
                  <form onSubmit={handleReviewLine} className="border border-[#E2E8F0] rounded-lg p-3 space-y-2.5 bg-slate-50/60">
                    <div className="text-xs font-bold text-[#1F2937]">
                      مراجعة السطر المحدد ({selectedBatchLine.lineKind === 'DepositNet' ? 'صافي وديعة — غير قابل للتجزئة' : selectedBatchLine.clientName})
                    </div>
                    <div className="grid grid-cols-1 sm:grid-cols-4 gap-2">
                      <select
                        value={reviewDecision}
                        onChange={(e) => setReviewDecision(e.target.value as PromoterLineDecision)}
                        className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                      >
                        <option value="Included">مدرج (Included)</option>
                        <option value="Excluded">مستبعد (Excluded)</option>
                        <option value="Deferred">مؤجل (Deferred)</option>
                      </select>
                      <AmountInput
                        disabled={selectedBatchLine.lineKind === 'DepositNet'}
                        value={reviewProposed}
                        onValueChange={setReviewProposed}
                        placeholder="المبلغ المقترح"
                        className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white disabled:bg-slate-100"
                      />
                      <input
                        type="text"
                        value={reviewReason}
                        onChange={(e) => setReviewReason(e.target.value)}
                        placeholder="السبب (إجباري عند الاستبعاد/التأجيل/التضمين الجزئي)"
                        className="sm:col-span-2 h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                      />
                    </div>
                    <button
                      type="submit"
                      disabled={busy}
                      className="h-8 px-4 rounded-lg bg-[#203A5C] text-white text-xs font-semibold"
                    >
                      حفظ قرار المراجعة
                    </button>
                  </form>
                )}

                {/* Single Promoter Cheque Issuance & Lifecycle (Approved only) */}
                {selectedBatch.status === 'Approved' && (
                  <div className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-3 bg-slate-50/60">
                    {!selectedBatch.cheque ? (
                      <form onSubmit={handleIssuePromoterCheque} className="flex flex-wrap items-end gap-2.5">
                        <FormField label="رقم شيك المرقي (SDC)" htmlFor="promoter-cheque-number" required>
                          <input
                            type="text"
                            dir="auto"
                            value={pcNumber}
                            onChange={(e) => setPcNumber(e.target.value)}
                            placeholder="CHQ-SDC-2026-..."
                            className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white code-input"
                            required
                          />
                        </FormField>
                        <FormField label="تاريخ الشيك" htmlFor="promoter-cheque-date" required>
                          <input
                            type="date"
                            dir="ltr"
                            value={pcDate}
                            onChange={(e) => setPcDate(e.target.value)}
                            className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white ltr-input"
                            required
                          />
                        </FormField>
                        <button
                          type="submit"
                          disabled={busy}
                          className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
                        >
                          إصدار شيك واحد بمبلغ {formatDzdCurrency(selectedBatch.totalAmountCentimes)}
                        </button>
                      </form>
                    ) : (
                      <div className="space-y-3">
                        <div className="flex flex-wrap justify-between gap-2 text-xs">
                          <span>
                            <strong>شيك المرقي رقم:</strong> <CodeValue value={selectedBatch.cheque.chequeNumber} className="font-bold" /> |{' '}
                            <strong>المبلغ:</strong>{' '}
                            <DzdAmount centimes={selectedBatch.cheque.amountCentimes} withCurrency className="font-bold" />
                          </span>
                          <span className="font-bold text-[#203A5C]">
                            الحالة: {LABELS.chequeLifecycle[selectedBatch.cheque.currentStatus]}
                          </span>
                        </div>

                        <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                          <input
                            type="text"
                            dir="auto"
                            value={pcEvidence}
                            onChange={(e) => setPcEvidence(e.target.value)}
                            placeholder="مرجع إثبات التسليم / الصرف..."
                            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white code-input"
                          />
                          <input
                            type="text"
                            value={pcNotes}
                            onChange={(e) => setPcNotes(e.target.value)}
                            placeholder="سبب الإرجاع/الرفض/الإلغاء..."
                            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                          />
                          <select
                            value={pcLedgerId}
                            onChange={(e) => setPcLedgerId(e.target.value)}
                            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                          >
                            <option value="">قيد صرف SDC مطابق للتصفية (Cleared)...</option>
                            {promoterClearCandidates.map((e) => (
                              <option key={e.id} value={e.id}>
                                {isolateLtr(e.evidenceReference || e.reference)} — {formatDzdCurrency(e.amountCentimes)}
                              </option>
                            ))}
                          </select>
                        </div>

                        <div className="flex flex-wrap gap-2">
                          <button
                            type="button"
                            disabled={busy || selectedBatch.cheque.currentStatus !== 'Issued'}
                            onClick={() => handlePromoterChequeEvent('Delivered')}
                            className="h-8 px-3 rounded-lg bg-[#203A5C] text-white text-xs font-semibold disabled:opacity-40"
                          >
                            تأكيد التسليم (Delivered)
                          </button>
                          <button
                            type="button"
                            disabled={busy || selectedBatch.cheque.currentStatus !== 'Delivered' || !pcLedgerId}
                            onClick={() => handlePromoterChequeEvent('Cleared')}
                            className="h-8 px-3 rounded-lg bg-emerald-700 text-white text-xs font-semibold disabled:opacity-40"
                          >
                            تأكيد الصرف (Cleared)
                          </button>
                          <button
                            type="button"
                            disabled={busy || !['Issued', 'Delivered'].includes(selectedBatch.cheque.currentStatus)}
                            onClick={() => handlePromoterChequeEvent('Returned')}
                            className="h-8 px-3 rounded-lg border border-amber-600 text-amber-800 text-xs font-semibold disabled:opacity-40"
                          >
                            إرجاع
                          </button>
                          <button
                            type="button"
                            disabled={busy || !['Issued', 'Delivered'].includes(selectedBatch.cheque.currentStatus)}
                            onClick={() => handlePromoterChequeEvent('Rejected')}
                            className="h-8 px-3 rounded-lg border border-red-600 text-red-700 text-xs font-semibold disabled:opacity-40"
                          >
                            رفض
                          </button>
                          <button
                            type="button"
                            disabled={busy || selectedBatch.cheque.currentStatus !== 'Issued'}
                            onClick={() => handlePromoterChequeEvent('Cancelled')}
                            className="h-8 px-3 rounded-lg border border-slate-400 text-slate-700 text-xs font-semibold disabled:opacity-40"
                          >
                            إلغاء
                          </button>
                        </div>
                      </div>
                    )}
                  </div>
                )}
              </>
            ) : (
              <div className="border border-dashed border-[#CBD5E1] rounded-lg p-6 text-center text-xs text-[#64748B]">
                استخرج الأهلية أعلاه ثم أنشئ مسودة دفعة أو اختر دفعة قائمة لعرض تفاصيلها وإصدار شيكها.
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
};
