import React from 'react';
import { Printer, X } from 'lucide-react';
import type { PromoterReportSnapshotDto } from '../types/compta.js';
import { LABELS, formatInteger, isolateLtr } from '../utils/format.js';
import { CodeValue, DateValue, DzdAmount, TimestampValue } from './BidiPrimitives.js';

interface PromoterReportModalProps {
  report: PromoterReportSnapshotDto;
  onClose: () => void;
}

export const PromoterReportModal: React.FC<PromoterReportModalProps> = ({ report, onClose }) => {
  const handlePrint = () => {
    window.print();
  };

  return (
    <div className="fixed inset-0 z-50 bg-slate-900/50 flex items-start justify-center p-4 overflow-y-auto print-only-container" dir="rtl">
      <div className="w-full max-w-6xl bg-white border border-[#E2E8F0] rounded-xl shadow-lg my-4 print-only-container">
        {/* Non-print Action Bar */}
        <div className="no-print flex items-center justify-between px-5 py-3.5 border-b border-[#E2E8F0] bg-[#F8FAFC]">
          <div>
            <h2 className="text-sm font-bold text-[#1F2937]">معاينة التقرير التفصيلي المعتمد لدفعة المرقي (A4 أفقي)</h2>
            <p className="text-xs text-[#64748B]">يُطبَع هذا الكشف من اللقطة المعتمدة الثابتة للدفعة والشيك.</p>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={handlePrint}
              className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white whitespace-nowrap shrink-0"
            >
              <Printer className="w-3.5 h-3.5" />
              <span>طباعة التقرير / تصدير PDF</span>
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

        {/* Printable Document Area (matches PromoterPaymentReportPrinter.cs) */}
        <div className="p-7 text-[#1F2937]">
          <h1 className="text-xl font-bold text-center mb-4">تقرير تفصيلي لدفعة المرقي العقاري</h1>

          <div className="border border-slate-300 rounded-lg p-3.5 mb-4 text-xs space-y-1.5 bg-slate-50/70">
            <div className="flex flex-wrap gap-x-6 gap-y-1">
              <span><strong>المرقي:</strong> {report.promoterName}</span>
              <span><strong>الحساب:</strong> {report.treasuryAccountName}</span>
              <span className="tabular-nums">
                <strong>الفترة:</strong> <DateValue isoDate={report.periodStart} /> — <DateValue isoDate={report.periodEnd} />
              </span>
            </div>
            <div className="flex flex-wrap gap-x-6 gap-y-1">
              <span><strong>رقم الشيك:</strong> <CodeValue value={report.chequeNumber} className="font-bold" /></span>
              <span className="tabular-nums"><strong>تاريخ الشيك:</strong> <DateValue isoDate={report.chequeDate} /></span>
              <span><strong>حالة الشيك:</strong> {LABELS.chequeLifecycle[report.chequeStatus]}</span>
              <span><strong>المستفيد:</strong> {report.promoterName}</span>
            </div>
            <div className="flex flex-wrap gap-x-6 gap-y-1 text-sm font-bold pt-1 border-t border-slate-200">
              <span className="tabular-nums">
                مبلغ الشيك: <DzdAmount centimes={report.totalAmountCentimes} withCurrency />
              </span>
              <span className="tabular-nums text-xs font-semibold text-slate-600 self-center">
                تاريخ الاعتماد: <TimestampValue unixMs={report.approvedAtUtcUnixMs} />
              </span>
              <span className="tabular-nums text-xs font-semibold text-slate-600 self-center">
                عدد الأسطر المضمّنة: {formatInteger(report.includedLineCount)}
              </span>
            </div>
          </div>

          <div className="overflow-x-auto">
            <table className="w-full border-collapse border border-slate-400 text-xs print-table">
              <thead>
                <tr className="bg-slate-200/80 text-right">
                  <th className="border border-slate-400 p-2 font-bold">الزبون</th>
                  <th className="border border-slate-400 p-2 font-bold">ملف التوثيق</th>
                  <th className="border border-slate-400 p-2 font-bold">المشروع / الوحدة</th>
                  <th className="border border-slate-400 p-2 font-bold">مصدر المبلغ</th>
                  <th className="border border-slate-400 p-2 font-bold">مصدر التمويل ومرجعه</th>
                  <th className="border border-slate-400 p-2 font-bold">مرجع المقبوض</th>
                  <th className="border border-slate-400 p-2 font-bold">التواريخ</th>
                  <th className="border border-slate-400 p-2 font-bold">المبالغ (دج)</th>
                </tr>
              </thead>
              <tbody>
                {report.includedLines.map((line) => {
                  const isDepositNet = line.lineKind === 'DepositNet';
                  const sourceLabel = isDepositNet
                    ? 'صافي وديعة'
                    : line.fundingReference
                      ? 'قرض بنكي محصّل'
                      : 'مقبوض زبون';
                  const fundingText =
                    [line.fundingPartyName, line.fundingReference ? isolateLtr(line.fundingReference) : null]
                      .filter(Boolean)
                      .join(' — ') || '—';
                  return (
                    <tr key={line.id} className="align-top border-b border-slate-300">
                      <td className="border border-slate-300 p-2">{line.clientName ?? 'وديعة'}</td>
                      <td className="border border-slate-300 p-2 mono-num">{line.officeFileReference}</td>
                      <td className="border border-slate-300 p-2">
                        <div><CodeValue value={line.projectReference} /></div>
                        <div className="text-slate-600"><CodeValue value={line.propertyUnitReference} /></div>
                      </td>
                      <td className="border border-slate-300 p-2">{sourceLabel}</td>
                      <td className="border border-slate-300 p-2">{fundingText}</td>
                      <td className="border border-slate-300 p-2 mono-num">{line.sourceReference}</td>
                      <td className="border border-slate-300 p-2 tabular-nums whitespace-nowrap">
                        {isDepositNet ? (
                          <>
                            <div>تاريخ الوديعة: <DateValue isoDate={line.sourceDate} /></div>
                            <div className="text-slate-500">التخصيص: غير منطبق</div>
                          </>
                        ) : (
                          <>
                            <div>التحصيل: <DateValue isoDate={line.sourceDate} /></div>
                            <div>التخصيص: <DateValue isoDate={line.allocationDate} /></div>
                          </>
                        )}
                      </td>
                      <td className="border border-slate-300 p-2 tabular-nums whitespace-nowrap">
                        {isDepositNet ? (
                          <>
                            <div className="flex justify-between gap-3">
                              <span>أصل الوديعة:</span>
                              <DzdAmount centimes={line.sourceAmountCentimes} />
                            </div>
                            <div className="flex justify-between gap-3">
                              <span>الضريبة:</span>
                              <DzdAmount centimes={line.correctedAmountCentimes} />
                            </div>
                            <div className="flex justify-between gap-3 font-bold text-[#203A5C]">
                              <span>صافي الوديعة المعتمد:</span>
                              <DzdAmount centimes={line.proposedAmountCentimes} />
                            </div>
                          </>
                        ) : (
                          <>
                            <div className="flex justify-between gap-3">
                              <span>المصدر:</span>
                              <DzdAmount centimes={line.sourceAmountCentimes} />
                            </div>
                            <div className="flex justify-between gap-3">
                              <span>التخصيص:</span>
                              <DzdAmount centimes={line.originalAllocatedAmountCentimes} />
                            </div>
                            <div className="flex justify-between gap-3">
                              <span>التصحيح:</span>
                              <DzdAmount centimes={line.correctedAtApprovalCentimes ?? line.correctedAmountCentimes} />
                            </div>
                            <div className="flex justify-between gap-3">
                              <span>المحجوز سابقاً:</span>
                              <DzdAmount centimes={line.reservedAtApprovalCentimes ?? line.reservedBeforeDraftCentimes} />
                            </div>
                            <div className="flex justify-between gap-3 font-bold text-[#203A5C]">
                              <span>المعتمد:</span>
                              <DzdAmount centimes={line.proposedAmountCentimes} />
                            </div>
                          </>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>

          <div className="mt-5 text-center text-base font-bold tabular-nums">
            الإجمالي المعتمد: <DzdAmount centimes={report.totalAmountCentimes} withCurrency />
            {' '}&nbsp;&nbsp;=&nbsp;&nbsp;{' '}
            مبلغ الشيك: <DzdAmount centimes={report.totalAmountCentimes} withCurrency />
          </div>
          <div className="mt-2 text-center text-[11px] text-[#64748B]">
            مرجع الدفعة: <CodeValue value={report.batchId} /> &nbsp;|&nbsp; أُعدّ هذا التقرير من اللقطة الثابتة للدفعة المعتمدة.
          </div>
        </div>
      </div>
    </div>
  );
};
