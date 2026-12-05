import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  FilePlus2,
  FileType2,
  Eye,
  Pencil,
  Printer,
  Save,
  Trash2,
  Download,
  Power,
} from 'lucide-react';
import { comptaApi } from '../../api/client.js';
import type { DocumentTemplateDto, WorkspaceSnapshotDto } from '../../types/compta.js';
import { formatDzdPlain, formatDateFr, isolateLtr } from '../../utils/format.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onError: (err: string) => void;
}

type DraftState = {
  id?: string;
  code: string;
  name: string;
  category: string;
  paperSize: string;
  orientation: string;
  bodyHtml: string;
  isActive: boolean;
};

const CATEGORY_LABELS: Record<string, string> = {
  Statement: 'كشف',
  Letter: 'خطاب',
  Report: 'تقرير',
  Notice: 'إشعار',
  Form: 'استمارة',
};

const CONTEXT_OPTIONS: Array<{ value: string; label: string; needs: 'party' | 'file' | 'account' | 'batch' | 'deposit' | 'none' }> = [
  { value: 'client-statement', label: 'كشف حساب زبون', needs: 'party' },
  { value: 'balance-letter', label: 'خطاب تأكيد رصيد', needs: 'party' },
  { value: 'file-statement', label: 'كشف حساب ملف توثيق', needs: 'file' },
  { value: 'treasury-statement', label: 'كشف حساب خزينة', needs: 'account' },
  { value: 'promoter-report', label: 'تقرير دفعة مرقي', needs: 'batch' },
  { value: 'deposit-notice', label: 'إشعار وديعة خزينة', needs: 'deposit' },
];

const PLACEHOLDERS: Record<string, Array<{ token: string; label: string }>> = {
  common: [
    { token: '{{office.name}}', label: 'اسم المكتب' },
    { token: '{{office.notary}}', label: 'الموثق' },
    { token: '{{office.wilaya}}', label: 'الولاية' },
    { token: '{{office.taxId}}', label: 'الرقم الجبائي' },
    { token: '{{office.address}}', label: 'العنوان' },
    { token: '{{generatedOn}}', label: 'تاريخ التوليد' },
  ],
  'client-statement': [
    { token: '{{party.name}}', label: 'اسم الزبون' },
    { token: '{{party.type}}', label: 'نوع الزبون' },
    { token: '{{totals.allocations}}', label: 'إجمالي التخصيصات' },
    { token: '{{totals.payments}}', label: 'إجمالي الدفعات' },
    { token: '{{totals.balance}}', label: 'الرصيد المستحق' },
    { token: '{{#each entries}}…{{/each}}', label: 'جدول القيود' },
  ],
  'balance-letter': [
    { token: '{{party.name}}', label: 'اسم الزبون' },
    { token: '{{totals.balance}}', label: 'الرصيد' },
    { token: '{{totals.allocations}}', label: 'التخصيصات' },
    { token: '{{totals.payments}}', label: 'الدفعات' },
  ],
  'file-statement': [
    { token: '{{file.reference}}', label: 'مرجع الملف' },
    { token: '{{file.title}}', label: 'عنوان الملف' },
    { token: '{{file.status}}', label: 'حالة الملف' },
    { token: '{{#each entries}}…{{/each}}', label: 'جدول القيود' },
  ],
  'treasury-statement': [
    { token: '{{account.label}}', label: 'اسم الحساب' },
    { token: '{{account.balance}}', label: 'الرصيد' },
    { token: '{{#each entries}}…{{/each}}', label: 'جدول القيود' },
  ],
  'promoter-report': [
    { token: '{{batch.promoter}}', label: 'اسم المرقي' },
    { token: '{{batch.period}}', label: 'الفترة' },
    { token: '{{batch.total}}', label: 'الإجمالي' },
    { token: '{{cheque.number}}', label: 'رقم الشيك' },
    { token: '{{#each lines}}…{{/each}}', label: 'جدول البنود' },
  ],
  'deposit-notice': [
    { token: '{{deposit.reference}}', label: 'مرجع الوديعة' },
    { token: '{{deposit.original}}', label: 'الأصل' },
    { token: '{{deposit.tax}}', label: 'الضريبة' },
    { token: '{{deposit.net}}', label: 'الصافي' },
    { token: '{{deposit.status}}', label: 'الحالة' },
  ],
};

const EMPTY_DRAFT: DraftState = {
  code: '',
  name: '',
  category: 'Statement',
  paperSize: 'A4',
  orientation: 'Portrait',
  bodyHtml: '<h1 class="doc-title">عنوان الوثيقة</h1>\n<p class="doc-subtitle">نص المقدمة — {{office.name}}</p>\n',
  isActive: true,
};

export const DocumentStudioSection: React.FC<Props> = ({ snapshot, onError }) => {
  const [templates, setTemplates] = useState<DocumentTemplateDto[]>([]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [draft, setDraft] = useState<DraftState>(EMPTY_DRAFT);
  const [isNew, setIsNew] = useState(false);
  const [saving, setSaving] = useState(false);
  const [rendering, setRendering] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [previewHtml, setPreviewHtml] = useState<string | null>(null);
  const [status, setStatus] = useState('اختر قالباً من القائمة أو أنشئ قالباً جديداً.');
  const [contextType, setContextType] = useState('client-statement');
  const [targetId, setTargetId] = useState('');
  const [accountCode, setAccountCode] = useState('OPN');
  const iframeRef = useRef<HTMLIFrameElement>(null);
  const bodyRef = useRef<HTMLTextAreaElement>(null);

  const loadTemplates = useCallback(async () => {
    try {
      const res = await comptaApi.listTemplates();
      setTemplates(res.templates);
      return res.templates;
    } catch (err) {
      onError((err as Error).message);
      return [] as DocumentTemplateDto[];
    }
  }, [onError]);

  useEffect(() => {
    void loadTemplates().then((list) => {
      const first = list.find((t) => t.code === 'client-statement') ?? list[0];
      if (first) selectTemplate(first);
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const selectTemplate = (t: DocumentTemplateDto) => {
    setSelectedId(t.id);
    setIsNew(false);
    setDraft({
      id: t.id,
      code: t.code,
      name: t.name,
      category: t.category,
      paperSize: t.paperSize,
      orientation: t.orientation,
      bodyHtml: t.bodyHtml,
      isActive: t.isActive,
    });
    setPreviewHtml(null);
    setStatus(`تم فتح القالب «${t.name}» — الإصدار ${t.version}.`);
  };

  const startNew = () => {
    setSelectedId(null);
    setIsNew(true);
    setDraft({ ...EMPTY_DRAFT });
    setPreviewHtml(null);
    setStatus('قالب جديد — أدخل الرمز والاسم ثم اكتب المحتوى.');
  };

  const targetOptions = useMemo(() => {
    switch (CONTEXT_OPTIONS.find((c) => c.value === contextType)?.needs) {
      case 'party':
        return snapshot.parties.map((p) => ({ value: p.id, label: p.displayName }));
      case 'file':
        return snapshot.officeFiles.map((f) => ({ value: f.id, label: `${f.reference} — ${f.title}` }));
      case 'batch':
        return snapshot.promoterBatches.map((b) => ({
          value: b.id,
          label: `${b.promoterName} — ${b.periodStart} → ${b.periodEnd}`,
        }));
      case 'deposit':
        return snapshot.officeDeposits.map((d) => ({
          value: d.id,
          label: `${d.reference} — ${formatDzdPlain(d.originalAmountCentimes)} دج`,
        }));
      default:
        return [];
    }
  }, [contextType, snapshot]);

  const needsTarget = CONTEXT_OPTIONS.find((c) => c.value === contextType)?.needs !== 'none'
    && CONTEXT_OPTIONS.find((c) => c.value === contextType)?.needs !== 'account';

  const insertToken = (token: string) => {
    const el = bodyRef.current;
    if (!el) {
      setDraft((d) => ({ ...d, bodyHtml: d.bodyHtml + token }));
      return;
    }
    const start = el.selectionStart;
    const end = el.selectionEnd;
    const next = draft.bodyHtml.slice(0, start) + token + draft.bodyHtml.slice(end);
    setDraft((d) => ({ ...d, bodyHtml: next }));
    requestAnimationFrame(() => {
      el.focus();
      el.selectionStart = el.selectionEnd = start + token.length;
    });
  };

  const handleSave = async () => {
    setSaving(true);
    try {
      const saved = await comptaApi.saveTemplate({
        id: draft.id,
        code: draft.code.trim(),
        name: draft.name.trim(),
        category: draft.category,
        paperSize: draft.paperSize,
        orientation: draft.orientation,
        bodyHtml: draft.bodyHtml,
        isActive: draft.isActive,
      });
      await loadTemplates();
      setSelectedId(saved.id);
      setIsNew(false);
      setDraft((d) => ({ ...d, id: saved.id }));
      setStatus(`تم حفظ القالب «${saved.name}» — الإصدار ${saved.version}.`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = async () => {
    if (!draft.id) return;
    if (!window.confirm('حذف هذا القالب نهائياً؟ لا يمكن التراجع.')) return;
    try {
      await comptaApi.deleteTemplate(draft.id);
      const list = await loadTemplates();
      setStatus('تم حذف القالب.');
      const next = list[0];
      if (next) selectTemplate(next);
      else startNew();
    } catch (err) {
      onError((err as Error).message);
    }
  };

  const handlePreview = async () => {
    if (!draft.id) {
      onError('احفظ القالب أولاً لمعاينته.');
      return;
    }
    if (needsTarget && !targetId) {
      onError('اختر الهدف (زبون/ملف/دفعة/وديعة) لمعاينة هذه الوثيقة.');
      return;
    }
    setRendering(true);
    try {
      const res = await comptaApi.renderTemplate(draft.id, {
        contextType,
        targetId: needsTarget ? targetId : undefined,
        accountCode: contextType === 'treasury-statement' ? accountCode : undefined,
        format: 'html',
      });
      setPreviewHtml(res.html ?? null);
      setStatus(`تم توليد معاينة «${res.title ?? draft.name}».`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setRendering(false);
    }
  };

  const handlePrint = () => {
    const frame = iframeRef.current;
    if (!frame || !previewHtml) {
      onError('ولّد المعاينة أولاً.');
      return;
    }
    frame.contentWindow?.focus();
    frame.contentWindow?.print();
  };

  const handleExportDocx = async () => {
    if (!draft.id) {
      onError('احفظ القالب أولاً لتصديره.');
      return;
    }
    if (needsTarget && !targetId) {
      onError('اختر الهدف لتصدير هذه الوثيقة.');
      return;
    }
    setExporting(true);
    try {
      const res = await comptaApi.renderTemplate(draft.id, {
        contextType,
        targetId: needsTarget ? targetId : undefined,
        accountCode: contextType === 'treasury-statement' ? accountCode : undefined,
        format: 'docx',
      });
      if (!res.base64Content || !res.fileName) {
        throw new Error('استجابة تصدير غير صالحة.');
      }
      const binary = Uint8Array.from(atob(res.base64Content), (c) => c.charCodeAt(0));
      const blob = new Blob([binary], {
        type: res.contentType ?? 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
      });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = res.fileName;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);
      setStatus(`تم تصدير ${res.fileName} — ملف Word قابل للتعديل.`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setExporting(false);
    }
  };

  const palette = [...(PLACEHOLDERS[contextType] ?? []), ...(PLACEHOLDERS.common ?? [])];
  const contextLabel = CONTEXT_OPTIONS.find((c) => c.value === contextType)?.label ?? contextType;

  return (
    <div className="space-y-4">
      {/* Toolbar */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-4 flex flex-wrap items-end gap-3">
        <div>
          <label className="block text-xs font-semibold text-[#475569] mb-1">سياق البيانات (نوع الوثيقة)</label>
          <select
            value={contextType}
            onChange={(e) => {
              setContextType(e.target.value);
              setTargetId('');
              setPreviewHtml(null);
            }}
            className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white min-w-[200px]"
          >
            {CONTEXT_OPTIONS.map((c) => (
              <option key={c.value} value={c.value}>
                {c.label}
              </option>
            ))}
          </select>
        </div>

        {CONTEXT_OPTIONS.find((c) => c.value === contextType)?.needs === 'account' ? (
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الحساب</label>
            <select
              value={accountCode}
              onChange={(e) => {
                setAccountCode(e.target.value);
                setPreviewHtml(null);
              }}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
            >
              <option value="OPN">OPN — حساب المكتب</option>
              <option value="SDC">SDC — حساب الزبائن</option>
            </select>
          </div>
        ) : needsTarget ? (
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الهدف</label>
            <select
              value={targetId}
              onChange={(e) => {
                setTargetId(e.target.value);
                setPreviewHtml(null);
              }}
              className="h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white min-w-[220px]"
            >
              <option value="">اختر {contextLabel}...</option>
              {targetOptions.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </select>
          </div>
        ) : null}

        <div className="flex-1" />

        <button
          type="button"
          onClick={() => void handlePreview()}
          disabled={rendering}
          className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-50"
        >
          <Eye className="w-3.5 h-3.5" />
          {rendering ? 'جاري التوليد...' : 'معاينة الوثيقة'}
        </button>
        <button
          type="button"
          onClick={handlePrint}
          disabled={!previewHtml}
          className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg border border-[#203A5C] text-[#203A5C] text-xs font-semibold hover:bg-blue-50 disabled:opacity-40"
        >
          <Printer className="w-3.5 h-3.5" />
          طباعة / PDF
        </button>
        <button
          type="button"
          onClick={() => void handleExportDocx()}
          disabled={exporting}
          className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg border border-[#15803D] text-[#15803D] text-xs font-semibold hover:bg-emerald-50 disabled:opacity-50"
        >
          <Download className="w-3.5 h-3.5" />
          {exporting ? 'جاري التصدير...' : 'تصدير Word (DOCX)'}
        </button>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-[290px_1fr] gap-4">
        {/* Template library */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl overflow-hidden self-start">
          <div className="flex items-center justify-between px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC]">
            <h3 className="text-sm font-bold text-[#1F2937]">مكتبة القوالب</h3>
            <button
              type="button"
              onClick={startNew}
              className="inline-flex items-center gap-1 text-xs font-semibold text-[#203A5C] hover:underline"
            >
              <FilePlus2 className="w-3.5 h-3.5" />
              جديد
            </button>
          </div>
          <div className="max-h-[560px] overflow-y-auto">
            {templates.length === 0 ? (
              <div className="p-4 text-xs text-[#64748B]">لا توجد قوالب بعد.</div>
            ) : (
              templates.map((t) => (
                <button
                  key={t.id}
                  type="button"
                  onClick={() => selectTemplate(t)}
                  className={`w-full text-right px-4 py-3 border-b border-slate-100 transition-colors ${
                    selectedId === t.id ? 'bg-blue-50/70 border-r-2 border-r-[#203A5C]' : 'hover:bg-slate-50'
                  }`}
                >
                  <div className="flex items-center gap-2">
                    <FileType2 className="w-3.5 h-3.5 text-[#203A5C] shrink-0" />
                    <span className="text-xs font-bold text-[#1F2937] truncate">{t.name}</span>
                    {!t.isActive && (
                      <span className="text-[10px] px-1 rounded bg-slate-200 text-slate-600">معطّل</span>
                    )}
                  </div>
                  <div className="flex items-center gap-2 mt-1 text-[10px] text-[#64748B]">
                    <span className="px-1.5 py-0.5 rounded bg-slate-100 border border-slate-200">
                      {CATEGORY_LABELS[t.category] ?? t.category}
                    </span>
                    <span dir="ltr">{isolateLtr(t.code)}</span>
                    <span>v{t.version}</span>
                    <span>{t.paperSize === 'A5' ? 'A5' : 'A4'}</span>
                    <span>{t.orientation === 'Landscape' ? 'عرضي' : 'طولي'}</span>
                  </div>
                </button>
              ))
            )}
          </div>
        </div>

        {/* Editor + preview */}
        <div className="space-y-4 min-w-0">
          <div className="bg-white border border-[#E2E8F0] rounded-xl p-4 space-y-3">
            <div className="flex items-center justify-between gap-2 flex-wrap">
              <h3 className="text-sm font-bold text-[#1F2937]">
                <Pencil className="w-3.5 h-3.5 inline ml-1" />
                {isNew ? 'قالب جديد' : 'تحرير القالب'}
              </h3>
              <div className="text-[11px] text-[#64748B]">{status}</div>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
              <div>
                <label className="block text-[11px] font-semibold text-[#475569] mb-1">الرمز (إنجليزي)</label>
                <input
                  type="text"
                  value={draft.code}
                  onChange={(e) => setDraft({ ...draft, code: e.target.value })}
                  placeholder="client-statement"
                  dir="ltr"
                  className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs font-mono bg-white"
                />
              </div>
              <div>
                <label className="block text-[11px] font-semibold text-[#475569] mb-1">الاسم (عربي)</label>
                <input
                  type="text"
                  value={draft.name}
                  onChange={(e) => setDraft({ ...draft, name: e.target.value })}
                  placeholder="كشف حساب زبون"
                  className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                />
              </div>
              <div>
                <label className="block text-[11px] font-semibold text-[#475569] mb-1">الفئة</label>
                <select
                  value={draft.category}
                  onChange={(e) => setDraft({ ...draft, category: e.target.value })}
                  className="w-full h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                >
                  {Object.entries(CATEGORY_LABELS).map(([value, label]) => (
                    <option key={value} value={value}>
                      {label}
                    </option>
                  ))}
                </select>
              </div>
              <div className="flex gap-2">
                <select
                  value={draft.paperSize}
                  onChange={(e) => setDraft({ ...draft, paperSize: e.target.value })}
                  className="flex-1 h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                  aria-label="مقاس الورق"
                >
                  <option value="A4">A4</option>
                  <option value="A5">A5</option>
                </select>
                <select
                  value={draft.orientation}
                  onChange={(e) => setDraft({ ...draft, orientation: e.target.value })}
                  className="flex-1 h-9 px-2 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                  aria-label="اتجاه الورق"
                >
                  <option value="Portrait">طولي</option>
                  <option value="Landscape">عرضي</option>
                </select>
              </div>
            </div>

            <div className="flex items-center gap-3 flex-wrap">
              <label className="inline-flex items-center gap-1.5 text-xs text-[#475569] cursor-pointer">
                <input
                  type="checkbox"
                  checked={draft.isActive}
                  onChange={(e) => setDraft({ ...draft, isActive: e.target.checked })}
                  className="accent-[#203A5C]"
                />
                <Power className="w-3 h-3" />
                القالب فعّال (متاح للتوليد)
              </label>
              <div className="flex-1" />
              <button
                type="button"
                onClick={() => void handleSave()}
                disabled={saving}
                className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-50"
              >
                <Save className="w-3.5 h-3.5" />
                {saving ? 'جاري الحفظ...' : 'حفظ القالب'}
              </button>
              {draft.id && (
                <button
                  type="button"
                  onClick={() => void handleDelete()}
                  className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-red-300 text-red-700 text-xs font-semibold hover:bg-red-50"
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  حذف
                </button>
              )}
            </div>

            {/* Placeholder palette */}
            <div className="border-t border-slate-100 pt-3">
              <div className="text-[11px] font-semibold text-[#475569] mb-1.5">
                حقول متاحة (انقر للإدراج) — سياق: {contextLabel}
              </div>
              <div className="flex flex-wrap gap-1.5">
                {palette.map((p) => (
                  <button
                    key={p.token + p.label}
                    type="button"
                    onClick={() => insertToken(p.token)}
                    className="px-2 py-1 rounded-md border border-[#CBD5E1] bg-slate-50 hover:bg-blue-50 hover:border-[#203A5C] text-[11px] text-[#475569]"
                    title={p.token}
                  >
                    {p.label}
                  </button>
                ))}
              </div>
            </div>

            <div>
              <label className="block text-[11px] font-semibold text-[#475569] mb-1">
                محتوى القالب (HTML مبسّط + {'{{placeholders}}'})
              </label>
              <textarea
                ref={bodyRef}
                value={draft.bodyHtml}
                onChange={(e) => setDraft({ ...draft, bodyHtml: e.target.value })}
                dir="ltr"
                spellCheck={false}
                rows={14}
                className="w-full px-3 py-2 border border-[#CBD5E1] rounded-lg text-xs font-mono leading-relaxed bg-white focus:outline-none focus:border-[#203A5C] focus:ring-2 focus:ring-[#203A5C]/20"
              />
              <div className="text-[10px] text-[#94A3B8] mt-1">
                تدعم: h1–h3, p, table/tr/th/td, strong, em, ul/li, br — مع حلقات {'{{#each entries}}'} ومتغيرات {'{{...}}'}.
              </div>
            </div>
          </div>

          {/* Preview */}
          <div className="bg-white border border-[#E2E8F0] rounded-xl overflow-hidden">
            <div className="px-4 py-2.5 border-b border-[#E2E8F0] bg-[#F8FAFC] flex items-center justify-between">
              <h3 className="text-sm font-bold text-[#1F2937]">معاينة الوثيقة (A4)</h3>
              <span className="text-[10px] text-[#94A3B8]">
                {previewHtml ? 'جاهزة للطباعة' : 'اضغط «معاينة الوثيقة»'}
              </span>
            </div>
            {previewHtml ? (
              <iframe
                ref={iframeRef}
                title="معاينة الوثيقة"
                srcDoc={previewHtml}
                className="w-full h-[640px] border-0 bg-[#EEF1F5]"
              />
            ) : (
              <div className="h-[320px] flex items-center justify-center text-xs text-[#94A3B8]">
                لا توجد معاينة بعد — اختر سياق البيانات والهدف ثم ولّد المعاينة.
              </div>
            )}
          </div>
        </div>
      </div>

      <div className="text-[11px] text-[#64748B] bg-[#F8FAFC] border border-[#E2E8F0] rounded-lg px-4 py-2.5">
        كل التواريخ المعروضة في السياقات: {formatDateFr(new Date().toISOString().slice(0, 10))} — التصدير DOCX
        يُبنى محلياً بدون أي مكتبات خارجية، والمعاينة تُطبع عبر متصفح الجهاز (PDF).
      </div>
    </div>
  );
};
