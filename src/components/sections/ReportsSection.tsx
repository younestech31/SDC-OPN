import React, { useMemo, useState } from 'react';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import { FileText, Printer, X } from 'lucide-react';
import type { WorkspaceSnapshotDto } from '../../types/compta.js';
import { formatDateFr, formatDzdCurrency, formatInteger, isolateLtr } from '../../utils/format.js';
import { CodeValue, DateValue, DzdAmount } from '../BidiPrimitives.js';
import { LedgerAndReconciliationSection } from './LedgerAndReconciliationSection.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

type ReportKind =
  | 'opn-statement'
  | 'sdc-statement'
  | 'client-statement'
  | 'file-statement'
  | 'unsettled-deposits'
  | 'uncleared-cheques'
  | 'promoter-payables';

interface StatementTarget {
  mode: 'client' | 'file';
  id: string;
}

/** Printable document shell shared by every MVP report. */
const PrintShell: React.FC<{
  title: string;
  subtitle?: string;
  snapshot: WorkspaceSnapshotDto;
  onClose: () => void;
  children: React.ReactNode;
}> = ({ title, subtitle, snapshot, onClose, children }) => {
  const profile = snapshot.officeProfile;
  return (
    <div className="fixed inset-0 z-50 bg-slate-900/50 flex items-start justify-center p-4 overflow-y-auto print-only-container" dir="rtl">
      <div className="w-full max-w-5xl bg-white border border-[#E2E8F0] rounded-xl shadow-lg my-4 print-only-container">
        <div className="no-print flex items-center justify-between px-5 py-3.5 border-b border-[#E2E8F0] bg-[#F8FAFC]">
          <div>
            <h2 className="text-sm font-bold text-[#1F2937]">{title}</h2>
            <p className="text-xs text-[#64748B]">معاينة قابلة للطباعة — تُطبع بترويسة بيانات المكتب.</p>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => window.print()}
              className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white whitespace-nowrap shrink-0"
            >
              <Printer className="w-3.5 h-3.5" />
              <span>طباعة / PDF</span>
            </button>
            <button
              type="button"
              onClick={onClose}
              className="inline-flex items-center gap-1 px-3 py-2 text-xs font-semibold rounded-lg border border-[#CBD5E1] bg-white text-[#475569] hover:bg-slate-50 whitespace-nowrap shrink-0"
            >
              <X className="w-3.5 h-3.5" />
              <span>إغلاق</span>
            </button>
          </div>
        </div>

        <div className="p-7 text-[#1F2937] space-y-4">
          {/* Office header metadata (Settings module) */}
          <div className="border border-slate-300 rounded-lg p-3.5 text-xs space-y-1 bg-slate-50/70">
            <div className="font-bold text-sm text-center">
              {profile.officeName || 'مكتب التوثيق (لم يتم إدخال الاسم بعد)'}
            </div>
            <div className="text-center text-[#475569]">
              الموثّق: {profile.notaryName || '—'} | الولاية: {profile.wilaya || '—'} | رقم التعريف الجبائي:{' '}
              {profile.taxId || '—'}
            </div>
            <div className="text-center text-[#475569]">{profile.address || ''}</div>
          </div>

          <h1 className="text-xl font-bold text-center">{title}</h1>
          {subtitle && <p className="text-xs text-center text-[#64748B]">{subtitle}</p>}
          {children}
          <div className="text-[11px] text-[#94A3B8] text-center pt-2 border-t border-slate-200">
            صدر من نظام ComptaOPN المحلي المشفّر — {formatDateFr(new Date().toISOString().slice(0, 10))} —
            بيانات اصطناعية/تشغيلية محلية دون اتصال بالإنترنت.
          </div>
        </div>
      </div>
    </div>
  );
};

/** Printable individual client or office-file statement (MVP Modules 2 & 6). */
export const ClientFileStatementModal: React.FC<{
  snapshot: WorkspaceSnapshotDto;
  target: StatementTarget;
  onClose: () => void;
}> = ({ snapshot, target, onClose }) => {
  const isClient = target.mode === 'client';
  const party = isClient ? snapshot.parties.find((p) => p.id === target.id) : null;
  const file = !isClient ? snapshot.officeFiles.find((f) => f.id === target.id) : null;

  const entries = useMemo(() => {
    const all = [...snapshot.sdcClientEntries];
    return all
      .filter((e) => (isClient ? e.partyId === target.id : e.officeFileId === target.id))
      .sort((a, b) => a.occurredOn.localeCompare(b.occurredOn) || a.recordedAtUtcUnixMs - b.recordedAtUtcUnixMs);
  }, [snapshot.sdcClientEntries, target.id, isClient]);

  const totals = useMemo(() => {
    let alloc = 0;
    let pay = 0;
    let corrections = 0;
    for (const e of entries) {
      if (e.entryType === 'Allocation') alloc += e.amountCentimes;
      else if (e.entryType === 'Payment') pay += e.amountCentimes;
      else corrections += e.amountCentimes;
    }
    return { alloc, pay, corrections, balance: alloc - pay };
  }, [entries]);

  const title = isClient
    ? `كشف حساب الزبون: ${party?.displayName ?? '—'}`
    : `كشف حساب الملف: ${file?.reference ?? '—'}${file?.title ? ` — ${file.title}` : ''}`;

  return (
    <PrintShell title={title} snapshot={snapshot} onClose={onClose}>
      <table className="w-full border-collapse border border-slate-400 text-xs print-table">
        <thead>
          <tr className="bg-slate-100">
            <th className="p-2 border border-slate-300">التاريخ</th>
            <th className="p-2 border border-slate-300">النوع</th>
            <th className="p-2 border border-slate-300">المبلغ (دج)</th>
            <th className="p-2 border border-slate-300">المرجع</th>
            <th className="p-2 border border-slate-300">الملف</th>
            <th className="p-2 border border-slate-300">ملاحظات</th>
          </tr>
        </thead>
        <tbody>
          {entries.length === 0 ? (
            <tr>
              <td colSpan={6} className="p-4 text-center border border-slate-300">
                لا توجد قيود مسجلة بعد.
              </td>
            </tr>
          ) : (
            entries.map((e) => (
              <tr key={e.id}>
                <td className="p-2 border border-slate-300 tabular-nums whitespace-nowrap">
                  <DateValue isoDate={e.occurredOn} />
                </td>
                <td className="p-2 border border-slate-300">
                  {e.entryType === 'Allocation' ? 'تخصيص' : e.entryType === 'Payment' ? 'دفعة' : 'تصحيح عكسي'}
                  {e.isReversed ? ' (مُصحَّح)' : ''}
                </td>
                <td className="p-2 border border-slate-300 font-bold amount-cell">
                  <DzdAmount centimes={e.amountCentimes} />
                </td>
                <td className="p-2 border border-slate-300"><CodeValue value={e.reference} /></td>
                <td className="p-2 border border-slate-300"><CodeValue value={e.officeFileReference} /></td>
                <td className="p-2 border border-slate-300">{e.notes || '—'}</td>
              </tr>
            ))
          )}
        </tbody>
      </table>

      <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-xs bg-slate-50 border border-slate-300 rounded-lg p-3">
        <div>
          <div className="text-[#64748B]">إجمالي التخصيصات</div>
          <div className="font-bold tabular-nums"><DzdAmount centimes={totals.alloc} withCurrency /></div>
        </div>
        <div>
          <div className="text-[#64748B]">إجمالي الدفعات</div>
          <div className="font-bold tabular-nums"><DzdAmount centimes={totals.pay} withCurrency /></div>
        </div>
        <div>
          <div className="text-[#64748B]">تصحيحات عكسية</div>
          <div className="font-bold tabular-nums"><DzdAmount centimes={totals.corrections} withCurrency /></div>
        </div>
        <div>
          <div className="text-[#64748B]">الرصيد المستحق</div>
          <div className="font-bold tabular-nums text-[#203A5C]">
            <DzdAmount centimes={totals.balance} withCurrency />
          </div>
        </div>
      </div>
    </PrintShell>
  );
};

const REPORT_CARDS: Array<{ kind: ReportKind; title: string; desc: string }> = [
  { kind: 'opn-statement', title: 'كشف حساب الخزينة OPN', desc: 'كل القيود المرحلة بالرصيد الجاري وبيان الإثبات.' },
  { kind: 'sdc-statement', title: 'كشف حساب الخزينة SDC', desc: 'كل القيود المرحلة بالرصيد الجاري وبيان الإثبات.' },
  { kind: 'client-statement', title: 'كشف حساب زبون', desc: 'كشف فردي قابل للطباعة لزبون محدد.' },
  { kind: 'file-statement', title: 'كشف حساب ملف توثيق', desc: 'كشف فردي قابل للطباعة لملف محدد.' },
  { kind: 'unsettled-deposits', title: 'الودائع غير المسوّاة', desc: 'ودائع لم تُسوَّها شيكات الضريبة والصافي بعد.' },
  { kind: 'uncleared-cheques', title: 'الشيكات غير المحصّلة', desc: 'واردة غير محصّلة + صادرة غير مخصومة.' },
  { kind: 'promoter-payables', title: 'مستحقات المرقّين', desc: 'دفعات وشيكات المرقّين حسب حالة الصرف.' },
];

export const ReportsSection: React.FC<Props> = ({ snapshot, onUpdated, onError }) => {
  const [activeReport, setActiveReport] = useState<ReportKind | null>(null);
  const [clientTarget, setClientTarget] = useState('');
  const [fileTarget, setFileTarget] = useState('');
  const [statementTarget, setStatementTarget] = useState<StatementTarget | null>(null);

  // UX-04: warn before leaving a report selection that still needs input.
  useUnsavedDraft({ clientTarget, fileTarget });

  const unsettledDeposits = useMemo(
    () => snapshot.officeDeposits.filter((d) => d.status !== 'Settled'),
    [snapshot.officeDeposits]
  );

  const unclearedCheques = useMemo(() => {
    const incoming = snapshot.incomingLoanCheques
      .filter((c) => c.currentStatus !== 'Collected' && c.currentStatus !== 'Cancelled' && c.currentStatus !== 'Rejected')
      .map((c) => ({
        key: `in-${c.id}`,
        family: 'شيك قرض وارد',
        number: c.chequeNumber,
        amountCentimes: c.chequeAmountCentimes,
        party: c.borrowerName,
        status: c.currentStatus,
      }));
    const settlement = snapshot.officeDeposits.flatMap((d) =>
      (d.settlement?.cheques ?? [])
        .filter((c) => c.currentStatus !== 'Cleared' && !c.isBatchConsolidated)
        .map((c) => ({
          key: `st-${c.id}`,
          family: `شيك تسوية ${c.chequeType === 'Tax' ? 'ضريبة' : 'صافي'}`,
          number: c.events.find((ev) => ev.chequeNumber)?.chequeNumber ?? '—',
          amountCentimes: c.amountCentimes,
          party: c.payeeName,
          status: c.currentStatus,
        }))
    );
    const promoter = snapshot.promoterBatches
      .filter((b) => b.cheque && b.cheque.currentStatus !== 'Cleared')
      .map((b) => ({
        key: `pr-${b.cheque!.id}`,
        family: 'شيك مرقي',
        number: b.cheque!.chequeNumber,
        amountCentimes: b.cheque!.amountCentimes,
        party: b.cheque!.payeeName,
        status: b.cheque!.currentStatus,
      }));
    return [...incoming, ...settlement, ...promoter];
  }, [snapshot]);

  const promoterPayables = useMemo(
    () =>
      snapshot.promoterBatches.map((b) => ({
        id: b.id,
        promoter: b.promoterName,
        period: `${b.periodStart} — ${b.periodEnd}`,
        status: b.status,
        totalCentimes: b.totalAmountCentimes,
        chequeNumber: b.cheque?.chequeNumber ?? '—',
        chequeStatus: b.cheque?.currentStatus ?? 'لم يُصدر',
        outstanding: b.cheque ? b.cheque.currentStatus !== 'Cleared' : b.status === 'Approved',
      })),
    [snapshot.promoterBatches]
  );

  const openStatementIfReady = (kind: ReportKind) => {
    if (kind === 'client-statement') {
      if (!clientTarget) {
        onError('اختر زبوناً من القائمة أولاً لعرض كشف حسابه.');
        return;
      }
      setStatementTarget({ mode: 'client', id: clientTarget });
      return;
    }
    if (kind === 'file-statement') {
      if (!fileTarget) {
        onError('اختر ملف توثيقاً من القائمة أولاً لعرض كشف حسابه.');
        return;
      }
      setStatementTarget({ mode: 'file', id: fileTarget });
      return;
    }
    setActiveReport(kind);
  };

  const renderReportBody = () => {
    switch (activeReport) {
      case 'opn-statement':
      case 'sdc-statement': {
        const code = activeReport === 'opn-statement' ? 'OPN' : 'SDC';
        const account = snapshot.accounts.find((a) => a.code === code);
        const entries = code === 'OPN' ? snapshot.opnLedgerEntries : snapshot.sdcLedgerEntries;
        const posted = entries.filter((e) => e.status === 'Posted');
        return (
          <>
            <div className="text-sm font-bold">
              الرصيد المرحّل الحالي: <DzdAmount centimes={account?.balanceCentimes ?? 0} withCurrency />
            </div>
            <table className="w-full border-collapse border border-slate-400 text-xs print-table">
              <thead>
                <tr className="bg-slate-100">
                  <th className="p-2 border border-slate-300">التاريخ</th>
                  <th className="p-2 border border-slate-300">الاتجاه</th>
                  <th className="p-2 border border-slate-300">المبلغ</th>
                  <th className="p-2 border border-slate-300">الرصيد الجديد</th>
                  <th className="p-2 border border-slate-300">وسيلة الدفع</th>
                  <th className="p-2 border border-slate-300">المرجع</th>
                  <th className="p-2 border border-slate-300">الإثبات</th>
                </tr>
              </thead>
              <tbody>
                {posted.length === 0 ? (
                  <tr>
                    <td colSpan={7} className="p-4 text-center border border-slate-300">لا توجد قيود مرحلة.</td>
                  </tr>
                ) : (
                  posted.map((e) => (
                    <tr key={e.id}>
                      <td className="p-2 border border-slate-300 tabular-nums whitespace-nowrap">
                        <DateValue isoDate={e.occurredOn} />
                      </td>
                      <td className="p-2 border border-slate-300">{e.direction === 'Receipt' ? 'قبض' : 'صرف'}</td>
                      <td className="p-2 border border-slate-300 font-bold amount-cell">
                        <DzdAmount centimes={e.amountCentimes} />
                      </td>
                      <td className="p-2 border border-slate-300 tabular-nums">
                        {e.newBalanceCentimes === null
                          ? '—'
                          : <DzdAmount centimes={e.newBalanceCentimes} />}
                      </td>
                      <td className="p-2 border border-slate-300">{e.paymentMethod || '—'}</td>
                      <td className="p-2 border border-slate-300"><CodeValue value={e.reference} /></td>
                      <td className="p-2 border border-slate-300"><CodeValue value={e.evidenceReference} /></td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </>
        );
      }
      case 'unsettled-deposits':
        return (
          <table className="w-full border-collapse border border-slate-400 text-xs print-table">
            <thead>
              <tr className="bg-slate-100">
                <th className="p-2 border border-slate-300">المرجع</th>
                <th className="p-2 border border-slate-300">الملف</th>
                <th className="p-2 border border-slate-300">المودع</th>
                <th className="p-2 border border-slate-300">الأصل</th>
                <th className="p-2 border border-slate-300">الضريبة</th>
                <th className="p-2 border border-slate-300">الصافي</th>
                <th className="p-2 border border-slate-300">الحالة</th>
              </tr>
            </thead>
            <tbody>
              {unsettledDeposits.length === 0 ? (
                <tr>
                  <td colSpan={7} className="p-4 text-center border border-slate-300">لا توجد ودائع غير مسوّاة — كل الودائع مسوّاة.</td>
                </tr>
              ) : (
                unsettledDeposits.map((d) => (
                  <tr key={d.id}>
                    <td className="p-2 border border-slate-300"><CodeValue value={d.reference} /></td>
                    <td className="p-2 border border-slate-300"><CodeValue value={d.officeFileReference} /></td>
                    <td className="p-2 border border-slate-300">{d.depositorName}</td>
                    <td className="p-2 border border-slate-300 font-bold amount-cell"><DzdAmount centimes={d.originalAmountCentimes} /></td>
                    <td className="p-2 border border-slate-300 amount-cell">
                      <DzdAmount centimes={d.taxVerification?.documentedDebtAmountCentimes ?? 0} />
                    </td>
                    <td className="p-2 border border-slate-300 amount-cell">
                      <DzdAmount centimes={d.settlement?.netAmountCentimes ?? 0} />
                    </td>
                    <td className="p-2 border border-slate-300 font-semibold">{d.status}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        );
      case 'uncleared-cheques':
        return (
          <table className="w-full border-collapse border border-slate-400 text-xs print-table">
            <thead>
              <tr className="bg-slate-100">
                <th className="p-2 border border-slate-300">العائلة</th>
                <th className="p-2 border border-slate-300">رقم الشيك</th>
                <th className="p-2 border border-slate-300">المبلغ</th>
                <th className="p-2 border border-slate-300">الطرف</th>
                <th className="p-2 border border-slate-300">الحالة</th>
              </tr>
            </thead>
            <tbody>
              {unclearedCheques.length === 0 ? (
                <tr>
                  <td colSpan={5} className="p-4 text-center border border-slate-300">لا توجد شيكات معلّقة — كل الشيكات محصّلة.</td>
                </tr>
              ) : (
                unclearedCheques.map((c) => (
                  <tr key={c.key}>
                    <td className="p-2 border border-slate-300">{c.family}</td>
                    <td className="p-2 border border-slate-300"><CodeValue value={c.number} /></td>
                    <td className="p-2 border border-slate-300 font-bold amount-cell"><DzdAmount centimes={c.amountCentimes} /></td>
                    <td className="p-2 border border-slate-300">{c.party}</td>
                    <td className="p-2 border border-slate-300 font-semibold">{c.status}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        );
      case 'promoter-payables':
        return (
          <table className="w-full border-collapse border border-slate-400 text-xs print-table">
            <thead>
              <tr className="bg-slate-100">
                <th className="p-2 border border-slate-300">المرقي</th>
                <th className="p-2 border border-slate-300">الفترة</th>
                <th className="p-2 border border-slate-300">إجمالي الدفعة</th>
                <th className="p-2 border border-slate-300">رقم الشيك</th>
                <th className="p-2 border border-slate-300">حالة الشيك</th>
                <th className="p-2 border border-slate-300">مستحق؟</th>
              </tr>
            </thead>
            <tbody>
              {promoterPayables.length === 0 ? (
                <tr>
                  <td colSpan={6} className="p-4 text-center border border-slate-300">لا توجد دفعات مرقّين بعد.</td>
                </tr>
              ) : (
                promoterPayables.map((b) => (
                  <tr key={b.id}>
                    <td className="p-2 border border-slate-300">{b.promoter}</td>
                    <td className="p-2 border border-slate-300 tabular-nums whitespace-nowrap">{b.period}</td>
                    <td className="p-2 border border-slate-300 font-bold amount-cell"><DzdAmount centimes={b.totalCentimes} /></td>
                    <td className="p-2 border border-slate-300"><CodeValue value={b.chequeNumber} /></td>
                    <td className="p-2 border border-slate-300 font-semibold">{b.chequeStatus}</td>
                    <td className="p-2 border border-slate-300 font-semibold">
                      {b.outstanding ? <span className="text-amber-700">نعم (غير مسوّى)</span> : <span className="text-emerald-700">لا (مُسوّى)</span>}
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        );
      default:
        return null;
    }
  };

  const activeCard = REPORT_CARDS.find((c) => c.kind === activeReport);

  return (
    <div className="space-y-6">
      {/* Manual bank/treasury statement reconciliation */}
      <LedgerAndReconciliationSection
        snapshot={snapshot}
        mode="reconciliation"
        onUpdated={onUpdated}
        onError={onError}
      />

      {/* Printable MVP reports */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-4">
        <div className="pb-3 border-b border-[#E2E8F0]">
          <h3 className="text-base font-bold text-[#1F2937]">التقارير التشغيلية القابلة للطباعة</h3>
          <p className="text-xs text-[#64748B]">
            ستة تقارير MVP + كشفا زبون/ملف فردي — كلها بترويسة بيانات المكتب من وحدة الإعدادات.
          </p>
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-3">
          {REPORT_CARDS.map((card) => (
            <button
              key={card.kind}
              type="button"
              onClick={() => openStatementIfReady(card.kind)}
              className="text-right border border-[#E2E8F0] rounded-xl p-4 hover:border-[#203A5C] hover:bg-slate-50 transition-colors"
            >
              <div className="flex items-center gap-2 mb-1.5">
                <FileText className="w-4 h-4 text-[#203A5C] shrink-0" />
                <span className="text-sm font-bold text-[#1F2937]">{card.title}</span>
              </div>
              <p className="text-xs text-[#64748B] leading-relaxed">{card.desc}</p>
            </button>
          ))}
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 pt-2 border-t border-slate-100">
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الزبون (لكشف الحساب الفردي)</label>
            <select
              value={clientTarget}
              onChange={(e) => setClientTarget(e.target.value)}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">اختر زبوناً...</option>
              {snapshot.parties.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.displayName}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الملف (لكشف الحساب الفردي)</label>
            <select
              value={fileTarget}
              onChange={(e) => setFileTarget(e.target.value)}
              className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="">اختر ملفاً...</option>
              {snapshot.officeFiles.map((f) => (
                <option key={f.id} value={f.id}>
                  {f.reference} — {f.title}
                </option>
              ))}
            </select>
          </div>
        </div>
      </div>

      {/* Printable report modal */}
      {activeReport && activeCard && (
        <PrintShell
          title={activeCard.title}
          snapshot={snapshot}
          onClose={() => setActiveReport(null)}
        >
          {renderReportBody()}
        </PrintShell>
      )}

      {/* Client / file statement modal */}
      {statementTarget && (
        <ClientFileStatementModal
          snapshot={snapshot}
          target={statementTarget}
          onClose={() => setStatementTarget(null)}
        />
      )}
    </div>
  );
};
