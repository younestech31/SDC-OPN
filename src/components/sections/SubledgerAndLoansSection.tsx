import { financialMutationError } from '../../utils/financialMutationError.js';
import React, { useMemo, useState } from 'react';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import { comptaApi } from '../../api/client.js';
import type { LoanChequeEventType, PartyType, WorkspaceSnapshotDto } from '../../types/compta.js';
import { LABELS, formatDzd, formatDzdCurrency, formatTimestampFr, isolateLtr, todayIso } from '../../utils/format.js';
import { AmountInput, CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  mode?: 'clients' | 'loans';
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

export const SubledgerAndLoansSection: React.FC<Props> = ({ snapshot, mode = 'clients', onUpdated, onError }) => {
  // Party creation
  const [partyName, setPartyName] = useState('');
  const [partyType, setPartyType] = useState<PartyType>('Individual');
  const [partyNotes, setPartyNotes] = useState('');

  // Allocation / Payment
  const [entryType, setEntryType] = useState<'Allocation' | 'Payment'>('Allocation');
  const [clientPartyId, setClientPartyId] = useState('');
  const [sourceLedgerId, setSourceLedgerId] = useState('');
  const [entryAmount, setEntryAmount] = useState('');
  const [entryDate, setEntryDate] = useState(todayIso());
  const [entryFileId, setEntryFileId] = useState('');
  const [entryPromoterId, setEntryPromoterId] = useState('');
  const [entryRightsHolderId, setEntryRightsHolderId] = useState('');
  const [projectRef, setProjectRef] = useState('');
  const [unitRef, setUnitRef] = useState('');
  const [entryRef, setEntryRef] = useState('');
  const [entryNotes, setEntryNotes] = useState('');

  // Holds
  const [holdSourceId, setHoldSourceId] = useState('');
  const [holdAmount, setHoldAmount] = useState('');
  const [holdReason, setHoldReason] = useState('');
  const [selectedHoldId, setSelectedHoldId] = useState('');
  const [releaseAmount, setReleaseAmount] = useState('');
  const [releaseReason, setReleaseReason] = useState('');

  // Reversal
  const [selectedClientEntryId, setSelectedClientEntryId] = useState('');
  const [reverseReason, setReverseReason] = useState('');
  const [reverseAmount, setReverseAmount] = useState('');

  // Incoming Loan Cheques
  const [bankPartyId, setBankPartyId] = useState('');
  const [chequeNumber, setChequeNumber] = useState('');
  const [chequeDate, setChequeDate] = useState(todayIso());
  const [approvedLoan, setApprovedLoan] = useState('');
  const [releasedLoan, setReleasedLoan] = useState('');
  const [chequeAmount, setChequeAmount] = useState('');
  const [borrowerPartyId, setBorrowerPartyId] = useState('');
  const [loanFileId, setLoanFileId] = useState('');
  const [loanPromoterId, setLoanPromoterId] = useState('');
  const [loanRef, setLoanRef] = useState('');
  const [loanProject, setLoanProject] = useState('');
  const [loanUnit, setLoanUnit] = useState('');
  const [selectedLoanChequeId, setSelectedLoanChequeId] = useState('');
  const [loanEventRef, setLoanEventRef] = useState('');
  const [loanEventNotes, setLoanEventNotes] = useState('');
  const [collectSdcReceiptId, setCollectSdcReceiptId] = useState('');

  const [busy, setBusy] = useState(false);

  // UX-04: warn before leaving with an unfinished party/allocation/hold/loan form.
  useUnsavedDraft({
    partyName, partyNotes, clientPartyId, sourceLedgerId, entryAmount, entryFileId, entryPromoterId,
    entryRightsHolderId, projectRef, unitRef, entryRef, entryNotes,
    holdSourceId, holdAmount, holdReason, releaseAmount, releaseReason,
    reverseReason, reverseAmount, bankPartyId, chequeNumber, approvedLoan, releasedLoan,
    chequeAmount, borrowerPartyId, loanFileId, loanPromoterId, loanRef, loanProject, loanUnit,
    loanEventRef, loanEventNotes,
  });

  const postedSdcDisbursements = useMemo(
    () => snapshot.sdcLedgerEntries.filter((e) => e.status === 'Posted' && e.direction === 'Disbursement'),
    [snapshot.sdcLedgerEntries]
  );

  const selectedLoanCheque = useMemo(
    () => snapshot.incomingLoanCheques.find((c) => c.id === selectedLoanChequeId) ?? null,
    [snapshot.incomingLoanCheques, selectedLoanChequeId]
  );

  const eligibleSdcReceiptsForCheque = useMemo(() => {
    if (!selectedLoanCheque) return [];
    const usedInCheques = new Set(
      snapshot.incomingLoanCheques.map((c) => c.collectedSdcEntryId).filter(Boolean) as string[]
    );
    const usedInDeposits = new Set(
      snapshot.officeDeposits.map((d) => d.sourceLedgerEntryId).filter(Boolean) as string[]
    );
    return snapshot.sdcLedgerEntries.filter(
      (e) =>
        e.status === 'Posted' &&
        e.direction === 'Receipt' &&
        e.amountCentimes === selectedLoanCheque.chequeAmountCentimes &&
        !usedInCheques.has(e.id) &&
        !usedInDeposits.has(e.id)
    );
  }, [selectedLoanCheque, snapshot]);

  const handleCreateParty = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.createParty({ displayName: partyName, partyType, notes: partyNotes });
      setPartyName('');
      setPartyNotes('');
      onUpdated(res.snapshot, 'تم إنشاء الطرف في الدليل.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إنشاء الطرف.');
    } finally {
      setBusy(false);
    }
  };

  const handleRecordClientEntry = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.recordClientEntry({
        entryType,
        partyId: clientPartyId,
        sourceLedgerEntryId: sourceLedgerId,
        amount: entryAmount,
        occurredOn: entryDate,
        officeFileId: entryFileId || undefined,
        promoterPartyId: entryPromoterId || undefined,
        rightsHolderPartyId: entryRightsHolderId || undefined,
        projectReference: projectRef || undefined,
        propertyUnitReference: unitRef || undefined,
        reference: entryRef || undefined,
        notes: entryNotes || undefined,
      });
      setEntryAmount('');
      setEntryRef('');
      setEntryNotes('');
      onUpdated(res.snapshot, entryType === 'Allocation' ? 'تم تخصيص القبض للزبون.' : 'تم تسجيل الصرف للزبون.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسجيل حركة الزبون.');
    } finally {
      setBusy(false);
    }
  };

  const handleCreateHold = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.createHold({
        sourceLedgerEntryId: holdSourceId,
        amount: holdAmount,
        reason: holdReason,
      });
      setHoldAmount('');
      setHoldReason('');
      onUpdated(res.snapshot, 'تم تسجيل حجز تخصيص على قيد قبض SDC.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسجيل الحجز.');
    } finally {
      setBusy(false);
    }
  };

  const handleReleaseHold = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedHoldId) return;
    setBusy(true);
    try {
      const res = await comptaApi.releaseHold(selectedHoldId, { amount: releaseAmount, reason: releaseReason });
      setReleaseAmount('');
      setReleaseReason('');
      onUpdated(res.snapshot, 'تم رفع الحجز (جزئياً أو كلياً) بنجاح.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر رفع الحجز.');
    } finally {
      setBusy(false);
    }
  };

  const handleReverse = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedClientEntryId) return;
    setBusy(true);
    try {
      const res = await comptaApi.reverseClientEntry(selectedClientEntryId, {
        occurredOn: todayIso(),
        notes: reverseReason,
        amount: reverseAmount,
      });
      setReverseReason('');
      setReverseAmount('');
      onUpdated(res.snapshot, 'تم تسجيل قيد تصحيح وعكس للحركة المختارة.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر عكس الحركة.');
    } finally {
      setBusy(false);
    }
  };

  const handleRegisterLoanCheque = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.registerLoanCheque({
        bankPartyId,
        chequeNumber,
        chequeDate,
        approvedLoanAmount: approvedLoan,
        releasedLoanAmount: releasedLoan,
        chequeAmount,
        borrowerPartyId,
        officeFileId: loanFileId,
        promoterPartyId: loanPromoterId,
        loanReference: loanRef,
        projectReference: loanProject,
        propertyUnitReference: loanUnit,
      });
      setChequeNumber('');
      setApprovedLoan('');
      setReleasedLoan('');
      setChequeAmount('');
      setLoanRef('');
      setSelectedLoanChequeId(res.id);
      onUpdated(res.snapshot, 'تم تسجيل شيك القرض البنكي الوارد.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسجيل شيك القرض.');
    } finally {
      setBusy(false);
    }
  };

  const handleLoanEvent = async (eventType: Exclude<LoanChequeEventType, 'Received'>) => {
    if (!selectedLoanCheque) return;
    setBusy(true);
    try {
      const res = await comptaApi.recordLoanChequeEvent(selectedLoanCheque.id, {
        eventType,
        reference: loanEventRef || undefined,
        notes: loanEventNotes || undefined,
        sdcLedgerEntryId: eventType === 'Collected' ? collectSdcReceiptId : undefined,
      });
      setLoanEventRef('');
      setLoanEventNotes('');
      setCollectSdcReceiptId('');
      onUpdated(res.snapshot, `تم تحديث دورة شيك القرض إلى: ${LABELS.loanEvent[eventType]}`);
    } catch (err) {
      onError(financialMutationError(err, 'تعذر تنفيذ الانتقال في دورة الشيك.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      {/* Section 6: SDC Client Subledger & Holds */}
      {mode !== 'loans' && (
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-5">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">دفتر الزبائن التفصيلي (SDC) وحجوزات التخصيص</h3>
          <p className="text-xs text-[#64748B]">
            توزيع قيود القبض المرحّلة في حساب SDC على الزبائن والمرقّين، مع منع تجاوز الرصيد وتجميد مبالغ مصدر الودائع تلقائياً.
          </p>
        </div>

        {/* Create Party + Balances */}
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
          <form onSubmit={handleCreateParty} className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-2.5">
            <h4 className="text-xs font-bold text-[#203A5C]">إضافة طرف جديد (زبون / مرقٍ / بنك / ضرائب)</h4>
            <input
              type="text"
              value={partyName}
              onChange={(e) => setPartyName(e.target.value)}
              placeholder="الاسم الكامل أو التسمية..."
              className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
            <select
              value={partyType}
              onChange={(e) => setPartyType(e.target.value as PartyType)}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="Individual">شخص طبيعي</option>
              <option value="Organization">شخص معنوي (شركة / بنك / قباضة)</option>
            </select>
            <input
              type="text"
              value={partyNotes}
              onChange={(e) => setPartyNotes(e.target.value)}
              placeholder="ملاحظات اختيارية..."
              className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            />
            <button
              type="submit"
              disabled={busy}
              className="w-full h-9 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold"
            >
              إضافة الطرف
            </button>
          </form>

          <div className="lg:col-span-2 overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-52 overflow-y-auto">
            <table className="w-full text-xs text-right border-collapse">
              <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
                <tr>
                  <th className="p-2 font-semibold">الطرف</th>
                  <th className="p-2 font-semibold">النوع</th>
                  <th className="p-2 font-semibold">المخصّص</th>
                  <th className="p-2 font-semibold">المصروف</th>
                  <th className="p-2 font-semibold">الرصيد الصافي (دج)</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.clientBalances.map((cb) => (
                  <tr key={cb.partyId} className="border-b border-slate-100">
                    <td className="p-2 font-semibold">{cb.partyName}</td>
                    <td className="p-2 text-[#64748B]">{LABELS.partyType[cb.partyType]}</td>
                    <td className="p-2 amount-cell"><DzdAmount centimes={cb.allocationsCentimes} /></td>
                    <td className="p-2 amount-cell"><DzdAmount centimes={cb.paymentsCentimes} /></td>
                    <td className="p-2 font-bold text-[#203A5C] amount-cell"><DzdAmount centimes={cb.balanceCentimes} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        {/* SDC Source Receipts Summary */}
        <div>
          <h4 className="text-xs font-bold text-[#1F2937] mb-2">حالة مصادر القبض المرحّلة في SDC</h4>
          <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-48 overflow-y-auto">
            <table className="w-full text-xs text-right border-collapse">
              <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
                <tr>
                  <th className="p-2 font-semibold">التاريخ</th>
                  <th className="p-2 font-semibold">المرجع / الإثبات</th>
                  <th className="p-2 font-semibold">المبلغ الأصلي</th>
                  <th className="p-2 font-semibold">الموزع للزبائن</th>
                  <th className="p-2 font-semibold">المحجوز</th>
                  <th className="p-2 font-semibold">المتاح للتخصيص</th>
                  <th className="p-2 font-semibold">الارتباط</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.sdcSourceReceipts.map((src) => (
                  <tr key={src.id} className="border-b border-slate-100">
                    <td className="p-2 tabular-nums whitespace-nowrap"><DateValue isoDate={src.occurredOn} /></td>
                    <td className="p-2"><CodeValue value={src.reference || src.evidenceReference || src.id.slice(0, 8)} /></td>
                    <td className="p-2 font-semibold amount-cell"><DzdAmount centimes={src.amountCentimes} /></td>
                    <td className="p-2 amount-cell"><DzdAmount centimes={src.allocatedCentimes} /></td>
                    <td className="p-2 amount-cell text-amber-700"><DzdAmount centimes={src.heldCentimes} /></td>
                    <td className="p-2 font-bold amount-cell text-emerald-700"><DzdAmount centimes={src.availableCentimes} /></td>
                    <td className="p-2 text-[#475569]">
                      {src.linkedDepositReference ? (
                        <>وديعة: <CodeValue value={src.linkedDepositReference} /></>
                      ) : src.linkedLoanChequeNumber ? (
                        <>شيك قرض: <CodeValue value={src.linkedLoanChequeNumber} /></>
                      ) : (
                        'قبض حر'
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        {/* Allocation or Payment Form */}
        <form onSubmit={handleRecordClientEntry} className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-3">
          <h4 className="text-xs font-bold text-[#203A5C]">تسجيل تخصيص قبض أو صرف للزبون (SDC)</h4>
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-2.5">
            <select
              value={entryType}
              onChange={(e) => {
                setEntryType(e.target.value as 'Allocation' | 'Payment');
                setSourceLedgerId('');
              }}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="Allocation">تخصيص قبض (Allocation)</option>
              <option value="Payment">صرف للزبون (Payment)</option>
            </select>

            <select
              value={clientPartyId}
              onChange={(e) => setClientPartyId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">اختر الزبون...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            <select
              value={sourceLedgerId}
              onChange={(e) => setSourceLedgerId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">اختر قيد SDC المصدري...</option>
              {entryType === 'Allocation'
                ? snapshot.sdcSourceReceipts
                    .filter((s) => s.availableCentimes > 0 && !s.linkedDepositReference)
                    .map((s) => (
                      <option key={s.id} value={s.id}>
                        {isolateLtr(s.reference || s.evidenceReference)} — المتاح: {formatDzdCurrency(s.availableCentimes)}
                      </option>
                    ))
                : postedSdcDisbursements.map((d) => (
                    <option key={d.id} value={d.id}>
                      {isolateLtr(d.reference || d.evidenceReference)} — {formatDzdCurrency(d.amountCentimes)}
                    </option>
                  ))}
            </select>

            <AmountInput
              value={entryAmount}
              onValueChange={setEntryAmount}
              placeholder="المبلغ (دج)..."
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />

            <input
              type="date"
              dir="ltr"
              value={entryDate}
              onChange={(e) => setEntryDate(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />

            <select
              value={entryFileId}
              onChange={(e) => setEntryFileId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">ملف التوثيق (مطلوب لأهلية المرقي)...</option>
              {snapshot.officeFiles.map((f) => (
                <option key={f.id} value={f.id}>
                  {isolateLtr(f.reference)} — {f.title}
                </option>
              ))}
            </select>

            <select
              value={entryPromoterId}
              onChange={(e) => setEntryPromoterId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">المرقي العقاري (اختياري)...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            <select
              value={entryRightsHolderId}
              onChange={(e) => setEntryRightsHolderId(e.target.value)}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">صاحب الحق (اختياري)...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>

            <input
              type="text"
              dir="auto"
              value={projectRef}
              onChange={(e) => setProjectRef(e.target.value)}
              placeholder="مرجع المشروع"
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
            />
            <input
              type="text"
              dir="auto"
              value={unitRef}
              onChange={(e) => setUnitRef(e.target.value)}
              placeholder="مرجع الوحدة العقارية"
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
            />
            <input
              type="text"
              value={entryNotes}
              onChange={(e) => setEntryNotes(e.target.value)}
              placeholder="ملاحظات / مرجع..."
              className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            />
            <button
              type="submit"
              disabled={busy}
              className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
            >
              {entryType === 'Allocation' ? 'تثبيت التخصيص' : 'تثبيت الصرف'}
            </button>
          </div>
        </form>

        {/* Holds & Releases */}
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          <form onSubmit={handleCreateHold} className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-2.5">
            <h4 className="text-xs font-bold text-[#1F2937]">تجميد / حجز تخصيص مؤقت على قبض SDC</h4>
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
              <select
                value={holdSourceId}
                onChange={(e) => setHoldSourceId(e.target.value)}
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                required
              >
                <option value="">مصدر القبض...</option>
                {snapshot.sdcSourceReceipts
                  .filter((s) => s.availableCentimes > 0 && !s.linkedDepositReference)
                  .map((s) => (
                    <option key={s.id} value={s.id}>
                      {isolateLtr(s.reference || s.evidenceReference)} ({formatDzd(s.availableCentimes)})
                    </option>
                  ))}
              </select>
              <AmountInput
                value={holdAmount}
                onValueChange={setHoldAmount}
                placeholder="مبلغ الحجز"
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                required
              />
              <input
                type="text"
                value={holdReason}
                onChange={(e) => setHoldReason(e.target.value)}
                placeholder="سبب الحجز (إجباري)"
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                required
              />
            </div>
            <button
              type="submit"
              disabled={busy}
              className="h-8 px-3 rounded-lg bg-[#B68A4B] hover:bg-[#9E753C] text-white text-xs font-semibold"
            >
              تسجيل الحجز
            </button>
          </form>

          <form onSubmit={handleReleaseHold} className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-2.5">
            <h4 className="text-xs font-bold text-[#1F2937]">رفع الحجز جزئياً أو كلياً</h4>
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
              <select
                value={selectedHoldId}
                onChange={(e) => setSelectedHoldId(e.target.value)}
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                required
              >
                <option value="">اختر حجزاً قائماً...</option>
                {snapshot.sdcAllocationHolds
                  .filter((h) => h.remainingCentimes > 0)
                  .map((h) => (
                    <option key={h.id} value={h.id}>
                      {isolateLtr(h.sourceReference || h.id.slice(0, 6))} — متبقٍ: {formatDzdCurrency(h.remainingCentimes)}
                    </option>
                  ))}
              </select>
              <AmountInput
                value={releaseAmount}
                onValueChange={setReleaseAmount}
                placeholder="مبلغ الرفع"
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                required
              />
              <input
                type="text"
                value={releaseReason}
                onChange={(e) => setReleaseReason(e.target.value)}
                placeholder="سبب الرفع (إجباري)"
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                required
              />
            </div>
            <button
              type="submit"
              disabled={busy || !selectedHoldId}
              className="h-8 px-3 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-40"
            >
              رفع الحجز
            </button>
          </form>
        </div>

        {/* Client Ledger Entries & Reversal */}
        <div className="space-y-2">
          <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-56 overflow-y-auto">
            <table className="w-full text-xs text-right border-collapse">
              <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
                <tr>
                  <th className="p-2 font-semibold">التاريخ</th>
                  <th className="p-2 font-semibold">الزبون</th>
                  <th className="p-2 font-semibold">النوع</th>
                  <th className="p-2 font-semibold">المبلغ (دج)</th>
                  <th className="p-2 font-semibold">الملف</th>
                  <th className="p-2 font-semibold">المرقي</th>
                  <th className="p-2 font-semibold">المشروع / الوحدة</th>
                  <th className="p-2 font-semibold">ملاحظات</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.sdcClientEntries.map((ce) => (
                  <tr
                    key={ce.id}
                    onClick={() => setSelectedClientEntryId(ce.id)}
                    className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                      selectedClientEntryId === ce.id ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <td className="p-2 tabular-nums whitespace-nowrap"><DateValue isoDate={ce.occurredOn} /></td>
                    <td className="p-2 font-semibold">{ce.partyName}</td>
                    <td className="p-2">{LABELS.sdcClientEntryType[ce.entryType]}</td>
                    <td className="p-2 font-bold amount-cell"><DzdAmount centimes={ce.amountCentimes} /></td>
                    <td className="p-2"><CodeValue value={ce.officeFileReference} /></td>
                    <td className="p-2">{ce.promoterName || '—'}</td>
                    <td className="p-2">
                      {[ce.projectReference ? isolateLtr(ce.projectReference) : null, ce.propertyUnitReference ? isolateLtr(ce.propertyUnitReference) : null]
                        .filter(Boolean)
                        .join(' / ') || '—'}
                    </td>
                    <td className="p-2 text-[#475569]">{ce.notes || '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <form onSubmit={handleReverse} className="flex flex-wrap items-center gap-2 pt-1">
            <span className="text-xs font-semibold text-[#475569]">تصحيح/عكس الحركة المحددة:</span>
            <AmountInput
              value={reverseAmount}
              onValueChange={setReverseAmount}
              placeholder="مبلغ جزئي (اختياري)"
              className="w-40 h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            />
            <input
              type="text"
              value={reverseReason}
              onChange={(e) => setReverseReason(e.target.value)}
              placeholder="سبب التصحيح الإجباري..."
              className="flex-1 min-w-[200px] h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
            <button
              type="submit"
              disabled={busy || !selectedClientEntryId}
              className="h-9 px-4 rounded-lg border border-red-600 text-red-700 hover:bg-red-50 text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
            >
              تسجيل عكس / تصحيح
            </button>
          </form>
        </div>
      </div>
      )}

      {/* Section 7: Incoming Bank Loan Cheques */}
      {mode !== 'clients' && (
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">شيكات القروض البنكية الواردة (Incoming Loan Cheques)</h3>
          <p className="text-xs text-[#64748B]">
            تتبّع القرض المعتمد، المفرج عنه، ومبلغ الشيك؛ لا يُعترف بالتحصيل ولا يصبح مؤهلاً للمرقي إلا عند ربطه بقيد قبض SDC مرحّل مطابق.
          </p>
        </div>

        <form onSubmit={handleRegisterLoanCheque} className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-2.5">
          <select
            value={bankPartyId}
            onChange={(e) => setBankPartyId(e.target.value)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            required
          >
            <option value="">البنك المصدر...</option>
            {snapshot.parties.map((p) => (
              <option key={p.id} value={p.id}>
                {p.displayName}
              </option>
            ))}
          </select>
          <input
            type="text"
            dir="auto"
            value={chequeNumber}
            onChange={(e) => setChequeNumber(e.target.value)}
            placeholder="رقم الشيك..."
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
          <input
            type="text"
            dir="auto"
            value={loanRef}
            onChange={(e) => setLoanRef(e.target.value)}
            placeholder="مرجع القرض البنكي..."
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
            required
          />
          <AmountInput
            value={approvedLoan}
            onValueChange={setApprovedLoan}
            placeholder="مبلغ القرض المعتمد"
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            required
          />
          <AmountInput
            value={releasedLoan}
            onValueChange={setReleasedLoan}
            placeholder="المبلغ المفرج عنه"
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            required
          />
          <AmountInput
            value={chequeAmount}
            onValueChange={setChequeAmount}
            placeholder="مبلغ الشيك"
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            required
          />
          <select
            value={borrowerPartyId}
            onChange={(e) => setBorrowerPartyId(e.target.value)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            required
          >
            <option value="">المقترض (الزبون)...</option>
            {snapshot.parties.map((p) => (
              <option key={p.id} value={p.id}>
                {p.displayName}
              </option>
            ))}
          </select>
          <select
            value={loanFileId}
            onChange={(e) => setLoanFileId(e.target.value)}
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
            value={loanPromoterId}
            onChange={(e) => setLoanPromoterId(e.target.value)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
          >
            <option value="">المرقي العقاري (اختياري)...</option>
            {snapshot.parties.map((p) => (
              <option key={p.id} value={p.id}>
                {p.displayName}
              </option>
            ))}
          </select>
          <input
            type="text"
            dir="auto"
            value={loanProject}
            onChange={(e) => setLoanProject(e.target.value)}
            placeholder="المشروع / الوحدة"
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
          />
          <button
            type="submit"
            disabled={busy}
            className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
          >
            استلام شيك القرض
          </button>
        </form>

        <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-56 overflow-y-auto">
          <table className="w-full text-xs text-right border-collapse">
            <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0] sticky top-0">
              <tr>
                <th className="p-2 font-semibold">رقم الشيك</th>
                <th className="p-2 font-semibold">البنك</th>
                <th className="p-2 font-semibold">المقترض</th>
                <th className="p-2 font-semibold">الملف</th>
                <th className="p-2 font-semibold">القرض / المفرج / الشيك (دج)</th>
                <th className="p-2 font-semibold">الحالة الحالية</th>
              </tr>
            </thead>
            <tbody>
              {snapshot.incomingLoanCheques.map((c) => (
                <tr
                  key={c.id}
                  onClick={() => setSelectedLoanChequeId(c.id)}
                  className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                    selectedLoanCheque?.id === c.id ? 'bg-blue-50/70' : ''
                  }`}
                >
                  <td className="p-2 font-bold"><CodeValue value={c.chequeNumber} /></td>
                  <td className="p-2">{c.bankName}</td>
                  <td className="p-2">{c.borrowerName}</td>
                  <td className="p-2"><CodeValue value={c.officeFileReference} /></td>
                  <td className="p-2 tabular-nums whitespace-nowrap">
                    <DzdAmount centimes={c.approvedLoanAmountCentimes} />
                    {' / '}
                    <DzdAmount centimes={c.releasedLoanAmountCentimes} />
                    {' / '}
                    <DzdAmount centimes={c.chequeAmountCentimes} className="font-bold text-[#203A5C]" />
                  </td>
                  <td className="p-2 font-semibold">{LABELS.loanEvent[c.currentStatus]}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        {selectedLoanCheque && (
          <div className="border border-[#E2E8F0] rounded-lg p-3.5 space-y-3 bg-slate-50/50">
            <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
              <span className="font-bold text-[#1F2937]">
                دورة الشيك المحدد: <CodeValue value={selectedLoanCheque.chequeNumber} /> (
                {LABELS.loanEvent[selectedLoanCheque.currentStatus]})
              </span>
              <span className="text-[#64748B]">
                السجل الزمني:{' '}
                {selectedLoanCheque.events
                  .map((ev) => `${LABELS.loanEvent[ev.eventType]} (${formatTimestampFr(ev.recordedAtUtcUnixMs)})`)
                  .join(' ← ')}
              </span>
            </div>

            <div className="grid grid-cols-1 md:grid-cols-3 gap-2">
              <input
                type="text"
                dir="auto"
                value={loanEventRef}
                onChange={(e) => setLoanEventRef(e.target.value)}
                placeholder="مرجع الإيداع / الحوالة..."
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white code-input"
              />
              <input
                type="text"
                value={loanEventNotes}
                onChange={(e) => setLoanEventNotes(e.target.value)}
                placeholder="ملاحظات / سبب الإرجاع أو الرفض..."
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              />
              <select
                value={collectSdcReceiptId}
                onChange={(e) => setCollectSdcReceiptId(e.target.value)}
                className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              >
                <option value="">قيد قبض SDC مطابق للتحصيل...</option>
                {eligibleSdcReceiptsForCheque.map((r) => (
                  <option key={r.id} value={r.id}>
                    {isolateLtr(r.evidenceReference || r.reference)} — {formatDzdCurrency(r.amountCentimes)}
                  </option>
                ))}
              </select>
            </div>

            <div className="flex flex-wrap gap-2">
              <button
                type="button"
                disabled={busy || !['Received', 'Returned'].includes(selectedLoanCheque.currentStatus)}
                onClick={() => handleLoanEvent('Deposited')}
                className="h-8 px-3 rounded-lg bg-[#203A5C] text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                إيداع للتحصيل
              </button>
              <button
                type="button"
                disabled={busy || selectedLoanCheque.currentStatus !== 'Deposited'}
                onClick={() => handleLoanEvent('PendingCollection')}
                className="h-8 px-3 rounded-lg bg-[#203A5C] text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                قيد التحصيل
              </button>
              <button
                type="button"
                disabled={
                  busy ||
                  selectedLoanCheque.currentStatus !== 'PendingCollection' ||
                  !collectSdcReceiptId
                }
                onClick={() => handleLoanEvent('Collected')}
                className="h-8 px-3 rounded-lg bg-emerald-700 text-white text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                تأكيد التحصيل في SDC
              </button>
              <button
                type="button"
                disabled={busy || !['Deposited', 'PendingCollection'].includes(selectedLoanCheque.currentStatus)}
                onClick={() => handleLoanEvent('Returned')}
                className="h-8 px-3 rounded-lg border border-amber-600 text-amber-800 text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                إرجاع
              </button>
              <button
                type="button"
                disabled={busy || selectedLoanCheque.currentStatus !== 'Received'}
                onClick={() => handleLoanEvent('Rejected')}
                className="h-8 px-3 rounded-lg border border-red-600 text-red-700 text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                رفض
              </button>
              <button
                type="button"
                disabled={busy || selectedLoanCheque.currentStatus !== 'Received'}
                onClick={() => handleLoanEvent('Cancelled')}
                className="h-8 px-3 rounded-lg border border-slate-400 text-slate-700 text-xs font-semibold disabled:opacity-40 whitespace-nowrap shrink-0"
              >
                إلغاء
              </button>
            </div>
          </div>
        )}
      </div>
      )}
    </div>
  );
};
