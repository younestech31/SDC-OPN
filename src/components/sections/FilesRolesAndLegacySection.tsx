import React, { useMemo, useState } from 'react';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import { comptaApi } from '../../api/client.js';
import type {
  FundPool,
  LedgerDirection,
  LegacyPartyRole,
  PartyFileRoleType,
  PaymentMethod,
  WorkspaceSnapshotDto,
} from '../../types/compta.js';
import { LABELS, isolateLtr, todayIso } from '../../utils/format.js';
import { AmountInput, CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';
import { AttachmentPanel } from '../AttachmentPanel.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

export const FilesRolesAndLegacySection: React.FC<Props> = ({ snapshot, onUpdated, onError }) => {
  // Files
  const [fileRef, setFileRef] = useState('');
  const [fileTitle, setFileTitle] = useState('');
  const [fileOpenedOn, setFileOpenedOn] = useState(todayIso());
  const [fileSearch, setFileSearch] = useState('');
  const [selectedFileId, setSelectedFileId] = useState('');

  // Party File Roles
  const [rolePartyId, setRolePartyId] = useState('');
  const [roleFileId, setRoleFileId] = useState('');
  const [roleType, setRoleType] = useState<PartyFileRoleType>('Client');

  // Legacy Cash Movements
  const [movFileId, setMovFileId] = useState('');
  const [movKind, setMovKind] = useState<LedgerDirection>('Receipt');
  const [movMethod, setMovMethod] = useState<PaymentMethod>('BankTransfer');
  const [movPool, setMovPool] = useState<FundPool>('OfficeOwn');
  const [movAmount, setMovAmount] = useState('');
  const [movDate, setMovDate] = useState(todayIso());
  const [movRef, setMovRef] = useState('');
  const [movNotes, setMovNotes] = useState('');
  const [selectedMovId, setSelectedMovId] = useState('');
  const [settleNote, setSettleNote] = useState('');

  // Legacy File Parties
  const [legFileId, setLegFileId] = useState('');
  const [legName, setLegName] = useState('');
  const [legRole, setLegRole] = useState<LegacyPartyRole>('Buyer');

  const [busy, setBusy] = useState(false);

  // UX-04: warn before leaving with an unfinished file/role/movement form.
  useUnsavedDraft({ fileRef, fileTitle, rolePartyId, roleFileId, movFileId, movAmount, movRef, movNotes, settleNote, legFileId, legName, legRole });

  const filteredFiles = useMemo(() => {
    const q = fileSearch.trim().toLowerCase();
    if (!q) return snapshot.officeFiles;
    return snapshot.officeFiles.filter(
      (f) => f.reference.toLowerCase().includes(q) || f.title.toLowerCase().includes(q)
    );
  }, [snapshot.officeFiles, fileSearch]);

  const selectedFile = useMemo(
    () => snapshot.officeFiles.find((f) => f.id === selectedFileId) ?? null,
    [snapshot.officeFiles, selectedFileId]
  );

  const selectedMovement = useMemo(
    () => snapshot.cashMovements.find((m) => m.id === selectedMovId) ?? null,
    [snapshot.cashMovements, selectedMovId]
  );

  const handleCreateFile = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.createFile({ reference: fileRef, title: fileTitle, openedOn: fileOpenedOn });
      setFileRef('');
      setFileTitle('');
      onUpdated(res.snapshot, 'تم إنشاء ملف التوثيق بنجاح.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إنشاء الملف.');
    } finally {
      setBusy(false);
    }
  };

  const handleFileStatus = async (status: 'Closed' | 'Archived') => {
    if (!selectedFile) return;
    setBusy(true);
    try {
      const res = await comptaApi.updateFileStatus(selectedFile.id, status);
      onUpdated(res.snapshot, status === 'Closed' ? 'تم إغلاق الملف.' : 'تمت أرشفة الملف.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تحديث حالة الملف.');
    } finally {
      setBusy(false);
    }
  };

  const handleAssignRole = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.assignPartyFileRole({
        partyId: rolePartyId,
        officeFileId: roleFileId,
        role: roleType,
      });
      onUpdated(res.snapshot, 'تم ربط دور الطرف بالملف بنجاح.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر ربط الدور بالملف.');
    } finally {
      setBusy(false);
    }
  };

  const handleRegisterMovement = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.registerMovement({
        officeFileId: movFileId,
        kind: movKind,
        paymentMethod: movMethod,
        fundPool: movPool,
        amount: movAmount,
        occurredOn: movDate,
        reference: movRef,
        notes: movNotes,
      });
      setMovAmount('');
      setMovRef('');
      setMovNotes('');
      onUpdated(res.snapshot, 'تم تسجيل الحركة النقدية التمهيدية.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسجيل الحركة.');
    } finally {
      setBusy(false);
    }
  };

  const handleSettleMovement = async (status: 'Confirmed' | 'Rejected') => {
    if (!selectedMovement) return;
    setBusy(true);
    try {
      const res = await comptaApi.settleMovement(selectedMovement.id, status, settleNote);
      setSettleNote('');
      onUpdated(res.snapshot, status === 'Confirmed' ? 'تم تأكيد تسوية الحركة.' : 'تم رفض تسوية الحركة.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تسوية الحركة.');
    } finally {
      setBusy(false);
    }
  };

  const handleAddLegacyParty = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      const res = await comptaApi.addLegacyParty({
        officeFileId: legFileId || undefined,
        fullName: legName,
        role: legRole,
      });
      setLegName('');
      onUpdated(res.snapshot, 'تمت إضافة الطرف التمهيدي للملف.');
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر إضافة الطرف.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      {/* Section 13a: Office Files */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-2 pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">ملفات التوثيق (إدارة، إغلاق، أرشفة)</h3>
          <input
            type="text"
            dir="auto"
            value={fileSearch}
            onChange={(e) => setFileSearch(e.target.value)}
            placeholder="بحث بالمرجع أو العنوان..."
            className="h-9 w-64 px-3 border border-[#CBD5E1] rounded-lg text-xs code-input"
          />
        </div>

        <form onSubmit={handleCreateFile} className="grid grid-cols-1 sm:grid-cols-4 gap-2.5 items-end">
          <input
            type="text"
            dir="auto"
            value={fileRef}
            onChange={(e) => setFileRef(e.target.value)}
            placeholder="مرجع الملف (مثال NOT-2026-003)"
            className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs code-input"
            required
          />
          <input
            type="text"
            value={fileTitle}
            onChange={(e) => setFileTitle(e.target.value)}
            placeholder="موضوع / عنوان الملف..."
            className="sm:col-span-2 h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs"
            required
          />
          <div className="flex gap-2">
            <input
              type="date"
              dir="ltr"
              value={fileOpenedOn}
              onChange={(e) => setFileOpenedOn(e.target.value)}
              className="flex-1 h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
            <button
              type="submit"
              disabled={busy}
              className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
            >
              فتح ملف
            </button>
          </div>
        </form>

        <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-52 overflow-y-auto">
          <table className="w-full text-xs text-right border-collapse">
            <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
              <tr>
                <th className="p-2 font-semibold">المرجع</th>
                <th className="p-2 font-semibold">العنوان</th>
                <th className="p-2 font-semibold">تاريخ الفتح</th>
                <th className="p-2 font-semibold">الحالة</th>
              </tr>
            </thead>
            <tbody>
              {filteredFiles.map((f) => (
                <tr
                  key={f.id}
                  onClick={() => setSelectedFileId(f.id)}
                  className={`border-b border-slate-100 cursor-pointer hover:bg-slate-50 ${
                    selectedFile?.id === f.id ? 'bg-blue-50/70' : ''
                  }`}
                >
                  <td className="p-2 font-bold"><CodeValue value={f.reference} /></td>
                  <td className="p-2">{f.title}</td>
                  <td className="p-2 tabular-nums"><DateValue isoDate={f.openedOn} /></td>
                  <td className="p-2 font-semibold">{LABELS.fileStatus[f.status]}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        {selectedFile && (
          <>
            <div className="flex items-center gap-2 text-xs">
              <span className="font-semibold text-[#475569]">
                الملف المحدد: <CodeValue value={selectedFile.reference} className="font-bold text-[#203A5C]" />
              </span>
              <button
                type="button"
                disabled={busy || selectedFile.status !== 'Open'}
                onClick={() => handleFileStatus('Closed')}
                className="h-8 px-3 rounded-lg border border-[#203A5C] text-[#203A5C] font-semibold disabled:opacity-40"
              >
                إغلاق الملف
              </button>
              <button
                type="button"
                disabled={busy || selectedFile.status === 'Archived'}
                onClick={() => handleFileStatus('Archived')}
                className="h-8 px-3 rounded-lg border border-slate-400 text-slate-700 font-semibold disabled:opacity-40"
              >
                أرشفة الملف
              </button>
            </div>
            <AttachmentPanel linkedType="file" linkedId={selectedFile.id} onError={onError} />
          </>
        )}
      </div>

      {/* Section 13b: Party File Roles */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <h3 className="text-base font-bold text-[#1F2937] pb-2 border-b border-[#E2E8F0]">أدوار الأطراف في الملفات</h3>
        <form onSubmit={handleAssignRole} className="grid grid-cols-1 sm:grid-cols-4 gap-2.5 items-end">
          <select
            value={rolePartyId}
            onChange={(e) => setRolePartyId(e.target.value)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            required
          >
            <option value="">الطرف...</option>
            {snapshot.parties.map((p) => (
              <option key={p.id} value={p.id}>
                {p.displayName}
              </option>
            ))}
          </select>
          <select
            value={roleFileId}
            onChange={(e) => setRoleFileId(e.target.value)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            required
          >
            <option value="">ملف التوثيق...</option>
            {snapshot.officeFiles.map((f) => (
              <option key={f.id} value={f.id}>
                {isolateLtr(f.reference)}
              </option>
            ))}
          </select>
          <select
            value={roleType}
            onChange={(e) => setRoleType(e.target.value as PartyFileRoleType)}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
          >
            {Object.entries(LABELS.partyFileRole).map(([k, v]) => (
              <option key={k} value={k}>
                {v}
              </option>
            ))}
          </select>
          <button
            type="submit"
            disabled={busy}
            className="h-9 px-4 rounded-lg bg-[#203A5C] text-white text-xs font-semibold"
          >
            ربط الدور بالملف
          </button>
        </form>

        <div className="overflow-x-auto border border-[#E2E8F0] rounded-lg max-h-48 overflow-y-auto">
          <table className="w-full text-xs text-right border-collapse">
            <thead className="bg-slate-50 text-[#475569] border-b border-[#E2E8F0]">
              <tr>
                <th className="p-2 font-semibold">الطرف</th>
                <th className="p-2 font-semibold">الملف</th>
                <th className="p-2 font-semibold">الدور</th>
              </tr>
            </thead>
            <tbody>
              {snapshot.partyFileRoles.map((r) => (
                <tr key={r.id} className="border-b border-slate-100">
                  <td className="p-2 font-medium">{r.partyName}</td>
                  <td className="p-2"><CodeValue value={r.officeFileReference} /></td>
                  <td className="p-2">{LABELS.partyFileRole[r.role]}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {/* Section 13c & 13d: Legacy Cash Movements & Legacy File Parties —
          RETIRED from the MVP UI by the Approved Charter (data stays stored for compatibility). */}
      {false && (
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <h3 className="text-sm font-bold text-[#1F2937] pb-2 border-b border-[#E2E8F0]">
            الحركات النقدية التمهيدية وتأكيد التسوية
          </h3>
          <form onSubmit={handleRegisterMovement} className="grid grid-cols-2 gap-2">
            <select
              value={movFileId}
              onChange={(e) => setMovFileId(e.target.value)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">اختر ملف التوثيق...</option>
              {snapshot.officeFiles.map((f) => (
                <option key={f.id} value={f.id}>
                  {isolateLtr(f.reference)}
                </option>
              ))}
            </select>
            <select
              value={movKind}
              onChange={(e) => setMovKind(e.target.value as LedgerDirection)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="Receipt">قبض</option>
              <option value="Disbursement">صرف</option>
            </select>
            <select
              value={movMethod}
              onChange={(e) => setMovMethod(e.target.value as PaymentMethod)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              {Object.entries(LABELS.paymentMethod).map(([k, v]) => (
                <option key={k} value={k}>
                  {v}
                </option>
              ))}
            </select>
            <select
              value={movPool}
              onChange={(e) => setMovPool(e.target.value as FundPool)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="OfficeOwn">حساب المكتب (OPN)</option>
              <option value="ClientHeld">حساب الزبائن (SDC)</option>
            </select>
            <AmountInput
              value={movAmount}
              onValueChange={setMovAmount}
              placeholder="المبلغ"
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
            <input
              type="date"
              dir="ltr"
              value={movDate}
              onChange={(e) => setMovDate(e.target.value)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs ltr-input"
              required
            />
            <input
              type="text"
              dir="auto"
              value={movRef}
              onChange={(e) => setMovRef(e.target.value)}
              placeholder="المرجع"
              className="col-span-2 h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs code-input"
            />
            <button type="submit" disabled={busy} className="col-span-2 h-8 rounded-lg bg-[#203A5C] text-white text-xs font-semibold">
              تسجيل حركة تمهيدية
            </button>
          </form>

          <div className="max-h-40 overflow-y-auto border border-[#E2E8F0] rounded-lg">
            <table className="w-full text-xs text-right border-collapse">
              <tbody>
                {snapshot.cashMovements.map((m) => (
                  <tr
                    key={m.id}
                    onClick={() => setSelectedMovId(m.id)}
                    className={`border-b border-slate-100 cursor-pointer ${
                      selectedMovement?.id === m.id ? 'bg-blue-50/70' : ''
                    }`}
                  >
                    <td className="p-2 tabular-nums"><DateValue isoDate={m.occurredOn} /></td>
                    <td className="p-2 font-bold amount-cell"><DzdAmount centimes={m.amountCentimes} /></td>
                    <td className="p-2">{LABELS.settlementStatus[m.settlementStatus]}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          {selectedMovement?.settlementStatus === 'Pending' && (
            <div className="flex flex-wrap gap-2">
              <input
                type="text"
                value={settleNote}
                onChange={(e) => setSettleNote(e.target.value)}
                placeholder="ملاحظة التسوية / سبب الرفض..."
                className="flex-1 h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
              />
              <button
                type="button"
                disabled={busy}
                onClick={() => handleSettleMovement('Confirmed')}
                className="h-8 px-3 rounded-lg bg-emerald-700 text-white text-xs font-semibold"
              >
                تأكيد
              </button>
              <button
                type="button"
                disabled={busy}
                onClick={() => handleSettleMovement('Rejected')}
                className="h-8 px-3 rounded-lg border border-red-600 text-red-700 text-xs font-semibold"
              >
                رفض
              </button>
            </div>
          )}
        </div>

        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <h3 className="text-sm font-bold text-[#1F2937] pb-2 border-b border-[#E2E8F0]">أطراف الملف التمهيدية</h3>
          <form onSubmit={handleAddLegacyParty} className="grid grid-cols-1 sm:grid-cols-3 gap-2">
            <select
              value={legFileId}
              onChange={(e) => setLegFileId(e.target.value)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              required
            >
              <option value="">اختر ملف التوثيق...</option>
              {snapshot.officeFiles.map((f) => (
                <option key={f.id} value={f.id}>
                  {isolateLtr(f.reference)}
                </option>
              ))}
            </select>
            <input
              type="text"
              value={legName}
              onChange={(e) => setLegName(e.target.value)}
              placeholder="الاسم الكامل..."
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
              required
            />
            <select
              value={legRole}
              onChange={(e) => setLegRole(e.target.value as LegacyPartyRole)}
              className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              {Object.entries(LABELS.legacyRole).map(([k, v]) => (
                <option key={k} value={k}>
                  {v}
                </option>
              ))}
            </select>
            <button type="submit" disabled={busy} className="sm:col-span-3 h-8 rounded-lg bg-[#203A5C] text-white text-xs font-semibold">
              إضافة طرف تمهيدي
            </button>
          </form>

          <div className="max-h-48 overflow-y-auto border border-[#E2E8F0] rounded-lg">
            <table className="w-full text-xs text-right border-collapse">
              <tbody>
                {snapshot.officeParties.map((p) => (
                  <tr key={p.id} className="border-b border-slate-100">
                    <td className="p-2 font-medium">{p.fullName}</td>
                    <td className="p-2">{LABELS.legacyRole[p.role]}</td>
                    <td className="p-2"><CodeValue value={p.officeFileReference} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>
      )}
    </div>
  );
};
