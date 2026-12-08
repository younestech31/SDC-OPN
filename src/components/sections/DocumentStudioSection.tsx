import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';
import {
  CheckCircle2,
  Download,
  Eye,
  FileCheck2,
  FilePlus2,
  FileType2,
  GitBranch,
  History,
  Pencil,
  RefreshCw,
  RotateCcw,
  Save,
  ShieldCheck,
  Trash2,
  X,
} from 'lucide-react';
import { comptaApi } from '../../api/client.js';
import type {
  DocumentCatalogTypeDto,
  DocumentEventDto,
  DocumentTemplateDto,
  DocumentTemplateVersionDto,
  IssuedDocumentSummaryDto,
  TemplateVersionStatus,
  WorkspaceSnapshotDto,
} from '../../types/compta.js';
import { formatDzdPlain, isolateLtr } from '../../utils/format.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onError: (err: string) => void;
}

type StudioTab = 'studio' | 'archive';

const CATEGORY_LABELS: Record<string, string> = {
  Statement: 'كشف',
  Letter: 'خطاب',
  Report: 'تقرير',
  Notice: 'إشعار',
  Form: 'استمارة',
};

const VERSION_STATUS_META: Record<TemplateVersionStatus, { label: string; badgeClass: string }> = {
  Draft: { label: 'مسودة', badgeClass: 'bg-amber-50 text-amber-800 border-amber-200' },
  Approved: { label: 'معتمد رسمياً', badgeClass: 'bg-emerald-50 text-emerald-800 border-emerald-200' },
  Retired: { label: 'نسخة سابقة', badgeClass: 'bg-slate-100 text-slate-600 border-slate-200' },
};

const EVENT_TYPE_LABELS: Record<string, string> = {
  TemplateVersionCreated: 'إنشاء مسودة قالب',
  TemplateVersionApproved: 'اعتماد نسخة قالب',
  PreviewGenerated: 'توليد معاينة PDF',
  Issued: 'إصدار رسمي مؤرشف',
  Revised: 'إصدار نسخة مصححة',
  PdfDownloaded: 'تحميل ملف PDF المؤرشف',
};

const FALLBACK_DOC_TYPES: Array<{ value: string; label: string; targetKind: string; requiresTargetId: boolean; requiresAccountCode: boolean }> = [
  { value: 'client-statement', label: 'كشف حساب زبون', targetKind: 'party', requiresTargetId: true, requiresAccountCode: false },
  { value: 'file-statement', label: 'كشف حساب ملف توثيق', targetKind: 'file', requiresTargetId: true, requiresAccountCode: false },
  { value: 'treasury-statement', label: 'كشف حساب خزينة', targetKind: 'treasury', requiresTargetId: false, requiresAccountCode: true },
  { value: 'balance-letter', label: 'خطاب تأكيد رصيد', targetKind: 'party', requiresTargetId: true, requiresAccountCode: false },
  { value: 'promoter-report', label: 'تقرير دفعة مرقّي', targetKind: 'batch', requiresTargetId: true, requiresAccountCode: false },
  { value: 'deposit-notice', label: 'إشعار وديعة خزينة', targetKind: 'deposit', requiresTargetId: true, requiresAccountCode: false },
];

function prettyJson(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

function base64ToPdfBlob(base64: string): Blob {
  const binary = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
  return new Blob([binary], { type: 'application/pdf' });
}

function downloadBlobFile(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function formatUnixMs(ms: number | null | undefined): string {
  if (!ms) return '—';
  return new Date(ms).toLocaleString('fr-FR', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  });
}

export const DocumentStudioSection: React.FC<Props> = ({ snapshot, onError }) => {
  const [activeSubTab, setActiveSubTab] = useState<StudioTab>('studio');
  const [catalog, setCatalog] = useState<DocumentCatalogTypeDto[]>([]);
  const [templates, setTemplates] = useState<DocumentTemplateDto[]>([]);
  const [versions, setVersions] = useState<DocumentTemplateVersionDto[]>([]);
  const [issuedDocs, setIssuedDocs] = useState<IssuedDocumentSummaryDto[]>([]);

  const [selectedTemplateId, setSelectedTemplateId] = useState<string | null>(null);
  const [selectedVersionId, setSelectedVersionId] = useState<string | null>(null);
  const [isNewTemplate, setIsNewTemplate] = useState(false);

  // New template header state (only used when creating custom template header)
  const [newTplCode, setNewTplCode] = useState('');
  const [newTplName, setNewTplName] = useState('');

  // Editable AST draft version fields
  const [docType, setDocType] = useState('client-statement');
  const [versionTitle, setVersionTitle] = useState('كشف حساب زبون');
  const [paperSize, setPaperSize] = useState<'A4' | 'A5'>('A4');
  const [orientation, setOrientation] = useState<'Portrait' | 'Landscape'>('Portrait');
  const [componentsJson, setComponentsJson] = useState('[]');
  const [versionNotes, setVersionNotes] = useState('');


  // Execution context
  const [targetId, setTargetId] = useState('');
  const [accountCode, setAccountCode] = useState<'OPN' | 'SDC'>('OPN');

  // UX-04: warn before leaving with an edited template draft.
  useUnsavedDraft({ newTplCode, newTplName, componentsJson, versionNotes, versionTitle, paperSize, orientation, targetId });

  // Action states
  const [savingVersion, setSavingVersion] = useState(false);
  const [approvingVersion, setApprovingVersion] = useState(false);
  const [previewing, setPreviewing] = useState(false);
  const [issuing, setIssuing] = useState(false);
  const [loadingArchive, setLoadingArchive] = useState(false);
  const [archiveFilterType, setArchiveFilterType] = useState('');

  // Preview PDF blob URL
  const [previewPdfUrl, setPreviewPdfUrl] = useState<string | null>(null);
  const [previewPdfBlob, setPreviewPdfBlob] = useState<Blob | null>(null);
  const [previewFileName, setPreviewFileName] = useState('preview.pdf');
  const [previewWarnings, setPreviewWarnings] = useState<string[]>([]);
  const [lastIssuedNotice, setLastIssuedNotice] = useState<{ documentNumber: string; sha256: string; id: string } | null>(null);
  const [statusMessage, setStatusMessage] = useState('اختر نوع الوثيقة ونسخة القالب للمعاينة أو الإصدار الرسمي بصيغة PDF.');

  // Modals for archive audit trail & linked revision
  const [eventsModalDoc, setEventsModalDoc] = useState<IssuedDocumentSummaryDto | null>(null);
  const [eventsModalItems, setEventsModalItems] = useState<DocumentEventDto[]>([]);
  const [loadingEvents, setLoadingEvents] = useState(false);

  const [reviseModalDoc, setReviseModalDoc] = useState<IssuedDocumentSummaryDto | null>(null);
  const [revisionReason, setRevisionReason] = useState('');
  const [revisionVersionId, setRevisionVersionId] = useState('');
  const [revising, setRevising] = useState(false);

  // Cache idempotency keys per operation tuple to prevent duplicate official issuances on retries
  const issueIdempotencyRef = useRef<{ signature: string; key: string } | null>(null);
  const reviseIdempotencyRef = useRef<{ signature: string; key: string } | null>(null);

  const revokePreviewUrl = useCallback((url: string | null) => {
    if (url) URL.revokeObjectURL(url);
  }, []);

  useEffect(() => {
    return () => {
      if (previewPdfUrl) URL.revokeObjectURL(previewPdfUrl);
    };
  }, [previewPdfUrl]);

  const currentSpec = useMemo(
    () => catalog.find((c) => c.documentType === docType) ?? null,
    [catalog, docType]
  );

  const docTypeChoices = useMemo(() => {
    if (catalog.length > 0) {
      return catalog.map((c) => ({
        value: c.documentType,
        label: c.displayName || c.title,
        targetKind: c.targetKind,
        requiresTargetId: c.requiresTargetId,
        requiresAccountCode: c.requiresAccountCode,
      }));
    }
    return FALLBACK_DOC_TYPES;
  }, [catalog]);

  const activeDocMeta = useMemo(
    () => docTypeChoices.find((c) => c.value === docType) ?? docTypeChoices[0],
    [docTypeChoices, docType]
  );

  const targetOptions = useMemo(() => {
    switch (activeDocMeta?.targetKind) {
      case 'party':
        return snapshot.parties.map((p) => ({ value: p.id, label: p.displayName }));
      case 'file':
        return snapshot.officeFiles.map((f) => ({ value: f.id, label: `${f.reference} — ${f.title}` }));
      case 'batch':
        return snapshot.promoterBatches.map((b) => ({
          value: b.id,
          label: `${b.promoterName} — ${b.periodStart} ← ${b.periodEnd}`,
        }));
      case 'deposit':
        return snapshot.officeDeposits.map((d) => ({
          value: d.id,
          label: `${d.reference} — ${formatDzdPlain(d.originalAmountCentimes)} دج`,
        }));
      default:
        return [];
    }
  }, [activeDocMeta, snapshot]);

  const selectedVersion = useMemo(
    () => versions.find((v) => v.id === selectedVersionId) ?? null,
    [versions, selectedVersionId]
  );

  const approvedVersion = useMemo(
    () => versions.find((v) => v.status === 'Approved') ?? null,
    [versions]
  );

  const applyVersionToEditor = useCallback((ver: DocumentTemplateVersionDto) => {
    setSelectedVersionId(ver.id);
    setDocType(ver.documentType);
    setVersionTitle(ver.title);
    setPaperSize(ver.paperSize);
    setOrientation(ver.orientation);
    setComponentsJson(prettyJson(ver.componentsJson));
    setVersionNotes(ver.notes ?? '');
  }, []);

  const loadVersionsForTemplate = useCallback(async (tpl: DocumentTemplateDto, catalogList: DocumentCatalogTypeDto[]) => {
    try {
      const res = await comptaApi.listTemplateVersions(tpl.id);
      const list = res.versions;
      setVersions(list);
      const preferred = list.find((v) => v.status === 'Approved') ?? list[0] ?? null;
      if (preferred) {
        applyVersionToEditor(preferred);
        setStatusMessage(`القالب «${tpl.name}» — النسخة المختارة v${preferred.versionNumber} (${VERSION_STATUS_META[preferred.status].label}).`);
      } else {
        setSelectedVersionId(null);
        const guessedType = catalogList.find((c) => c.documentType === tpl.code)?.documentType ?? 'client-statement';
        const spec = catalogList.find((c) => c.documentType === guessedType);
        setDocType(guessedType);
        setVersionTitle(tpl.name);
        setPaperSize(tpl.paperSize === 'A5' ? 'A5' : 'A4');
        setOrientation(tpl.orientation === 'Landscape' ? 'Landscape' : 'Portrait');
        setComponentsJson(prettyJson(spec?.defaultComponentsJson ?? '[]'));
        setVersionNotes('');
        setStatusMessage(`القالب «${tpl.name}» بدون نسخ AST محفوظة بعد — أنشئ المسودة v1.`);
      }
    } catch (err) {
      onError((err as Error).message);
    }
  }, [applyVersionToEditor, onError]);

  const loadArchive = useCallback(async (filterType?: string) => {
    setLoadingArchive(true);
    try {
      const res = await comptaApi.listDocuments(filterType ? { documentType: filterType } : undefined);
      setIssuedDocs(res.documents);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setLoadingArchive(false);
    }
  }, [onError]);

  const loadInitialData = useCallback(async () => {
    try {
      const [catRes, tplRes, docsRes] = await Promise.all([
        comptaApi.getDocumentCatalog(),
        comptaApi.listTemplates(),
        comptaApi.listDocuments(),
      ]);
      setCatalog(catRes.documentTypes);
      setTemplates(tplRes.templates);
      setIssuedDocs(docsRes.documents);

      const first = tplRes.templates.find((t) => t.code === 'client-statement') ?? tplRes.templates[0];
      if (first) {
        setSelectedTemplateId(first.id);
        setIsNewTemplate(false);
        await loadVersionsForTemplate(first, catRes.documentTypes);
      }
    } catch (err) {
      onError((err as Error).message);
    }
  }, [loadVersionsForTemplate, onError]);

  useEffect(() => {
    void loadInitialData();
  }, [loadInitialData]);

  const handleSelectTemplate = async (tpl: DocumentTemplateDto) => {
    setSelectedTemplateId(tpl.id);
    setIsNewTemplate(false);
    setTargetId('');
    revokePreviewUrl(previewPdfUrl);
    setPreviewPdfUrl(null);
    setPreviewPdfBlob(null);
    setPreviewWarnings([]);
    await loadVersionsForTemplate(tpl, catalog);
  };

  const startNewTemplate = () => {
    const spec = catalog.find((c) => c.documentType === docType) ?? catalog[0] ?? null;
    setSelectedTemplateId(null);
    setSelectedVersionId(null);
    setVersions([]);
    setIsNewTemplate(true);
    setNewTplCode('');
    setNewTplName('');
    if (spec) {
      setDocType(spec.documentType);
      setVersionTitle(spec.displayName);
      setPaperSize(spec.defaultPaperSize);
      setOrientation(spec.defaultOrientation);
      setComponentsJson(prettyJson(spec.defaultComponentsJson));
    }
    setVersionNotes('');
    revokePreviewUrl(previewPdfUrl);
    setPreviewPdfUrl(null);
    setPreviewPdfBlob(null);
    setStatusMessage('قالب جديد: حدّد نوع الوثيقة الرسمي والاسم ثم احفظ مسودة النسخة الأولى.');
  };

  const resetSchemaToDefault = () => {
    if (!currentSpec?.defaultComponentsJson) return;
    setComponentsJson(prettyJson(currentSpec.defaultComponentsJson));
    setStatusMessage(`تمت استعادة بنية المكونات الافتراضية لنوع «${currentSpec.displayName}».`);
  };

  const appendAstComponent = (node: Record<string, unknown>) => {
    try {
      const parsed = JSON.parse(componentsJson) as unknown;
      const arr = Array.isArray(parsed) ? [...parsed, node] : [node];
      setComponentsJson(JSON.stringify(arr, null, 2));
    } catch {
      onError('صيغة JSON الحالية في المحرر غير صالحة؛ صححها أو استعد البنية الافتراضية قبل الإدراج.');
    }
  };

  const appendFieldComponent = (fieldKey: string, label: string) => {
    appendAstComponent({ kind: 'Field', label, fieldKey });
  };

  const appendDatasetTable = (datasetKey: string, label: string) => {
    const ds = currentSpec?.allowedDatasets.find((d) => d.datasetKey === datasetKey);
    if (!ds) return;
    appendAstComponent({
      kind: 'Table',
      title: label,
      datasetKey: ds.datasetKey,
      columns: ds.columns.map((c) => ({ header: c.header, fieldKey: c.key, isNumeric: c.isNumeric })),
    });
  };

  const handleSaveDraftVersion = async () => {
    try {
      const parsedAst = JSON.parse(componentsJson) as unknown;
      if (!Array.isArray(parsedAst) || parsedAst.length === 0) {
        onError('يجب أن تكون بنية المكوّنات مصفوفة JSON تحتوي على مكوّن واحد على الأقل.');
        return;
      }
    } catch {
      onError('بنية JSON للمكوّنات غير صالحة نحوياً.');
      return;
    }

    setSavingVersion(true);
    try {
      let tplId = selectedTemplateId;
      if (isNewTemplate || !tplId) {
        const cleanCode = newTplCode.trim();
        const cleanName = newTplName.trim() || versionTitle.trim();
        if (!cleanCode || cleanCode.length < 2) {
          onError('أدخل رمز القالب بالإنجليزية (حرفان على الأقل).');
          setSavingVersion(false);
          return;
        }
        if (!cleanName || cleanName.length < 2) {
          onError('أدخل اسم القالب.');
          setSavingVersion(false);
          return;
        }
        const savedHeader = await comptaApi.saveTemplate({
          code: cleanCode,
          name: cleanName,
          category: currentSpec?.defaultCategory ?? 'Statement',
          paperSize,
          orientation,
          bodyHtml: `AST:${docType}`,
          isActive: true,
        });
        tplId = savedHeader.id;
        setSelectedTemplateId(tplId);
        setIsNewTemplate(false);
        const tplList = await comptaApi.listTemplates();
        setTemplates(tplList.templates);
      }

      const createdVersion = await comptaApi.createTemplateVersion(tplId, {
        documentType: docType,
        title: versionTitle.trim(),
        paperSize,
        orientation,
        componentsJson,
        notes: versionNotes.trim() || undefined,
      });

      const verRes = await comptaApi.listTemplateVersions(tplId);
      setVersions(verRes.versions);
      applyVersionToEditor(createdVersion);
      setStatusMessage(`تم حفظ المسودة الجديدة v${createdVersion.versionNumber} — يمكنك معاينتها أو اعتمادها للإصدار الرسمي.`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setSavingVersion(false);
    }
  };

  const handleApproveVersion = async (ver: DocumentTemplateVersionDto) => {
    setApprovingVersion(true);
    try {
      const approved = await comptaApi.approveTemplateVersion(ver.id);
      const verRes = await comptaApi.listTemplateVersions(ver.templateId);
      setVersions(verRes.versions);
      applyVersionToEditor(approved);
      setStatusMessage(`تم اعتماد النسخة v${approved.versionNumber} بنجاح وهي الآن النسخة الرسمية لإصدار PDF.`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setApprovingVersion(false);
    }
  };

  const handleDeleteTemplate = async () => {
    if (!selectedTemplateId) return;
    if (!window.confirm('حذف القالب المخصّص نهائياً؟ (القوالب الصادرة منها وثائق لا تُحذف لحماية الأرشيف)')) return;
    try {
      await comptaApi.deleteTemplate(selectedTemplateId);
      const listRes = await comptaApi.listTemplates();
      setTemplates(listRes.templates);
      const next = listRes.templates[0];
      if (next) {
        await handleSelectTemplate(next);
      } else {
        startNewTemplate();
      }
      setStatusMessage('تم حذف القالب.');
    } catch (err) {
      onError((err as Error).message);
    }
  };

  const handlePreviewPdf = async () => {
    if (activeDocMeta?.requiresTargetId && !targetId) {
      onError('اختر الهدف المطلوب (الزبون / الملف / الدفعة / الوديعة) قبل توليد معاينة PDF.');
      return;
    }
    setPreviewing(true);
    try {
      const res = await comptaApi.previewDocument({
        documentType: docType,
        templateId: selectedTemplateId ?? undefined,
        templateVersionId: selectedVersionId ?? undefined,
        draftComponentsJson: componentsJson,
        paperSize,
        orientation,
        targetId: activeDocMeta?.requiresTargetId ? targetId : undefined,
        accountCode: activeDocMeta?.requiresAccountCode ? accountCode : undefined,
      });

      const blob = base64ToPdfBlob(res.pdfBase64);
      const nextUrl = URL.createObjectURL(blob);
      revokePreviewUrl(previewPdfUrl);
      setPreviewPdfUrl(nextUrl);
      setPreviewPdfBlob(blob);
      setPreviewFileName(res.fileName);
      setPreviewWarnings(res.warnings);
      setStatusMessage(`تم توليد معاينة PDF (غير رسمية — مسودة) بمقاس ${res.paperSize} (${res.orientation === 'Landscape' ? 'عرضي' : 'طولي'}).`);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setPreviewing(false);
    }
  };

  const handleIssueOfficial = async () => {
    if (activeDocMeta?.requiresTargetId && !targetId) {
      onError('اختر الهدف المطلوب لإصدار الوثيقة الرسمية.');
      return;
    }
    const targetApproved = selectedVersion?.status === 'Approved' ? selectedVersion : approvedVersion;
    if (!targetApproved) {
      onError('يجب اعتماد نسخة قالب أولاً قبل الإصدار الرسمي للوثيقة.');
      return;
    }

    const sig = `${docType}:${targetApproved.id}:${targetId || accountCode}`;
    if (!issueIdempotencyRef.current || issueIdempotencyRef.current.signature !== sig) {
      issueIdempotencyRef.current = { signature: sig, key: crypto.randomUUID() };
    }

    setIssuing(true);
    try {
      const issued = await comptaApi.issueDocument({
        documentType: docType,
        templateId: targetApproved.templateId,
        templateVersionId: targetApproved.id,
        targetId: activeDocMeta?.requiresTargetId ? targetId : undefined,
        accountCode: activeDocMeta?.requiresAccountCode ? accountCode : undefined,
        idempotencyKey: issueIdempotencyRef.current.key,
      });
      issueIdempotencyRef.current = null;
      setLastIssuedNotice({
        documentNumber: issued.documentNumber,
        sha256: issued.sha256,
        id: issued.id,
      });
      setStatusMessage(`تم إصدار الوثيقة الرسمية ${issued.documentNumber} وحفظها غير قابلة للتعديل في الأرشيف.`);
      await loadArchive(archiveFilterType || undefined);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setIssuing(false);
    }
  };

  const handleDownloadArchivedPdf = async (docId: string, docNumber: string) => {
    try {
      const blob = await comptaApi.getDocumentPdf(docId);
      downloadBlobFile(blob, `${docNumber}.pdf`);
      await loadArchive(archiveFilterType || undefined);
    } catch (err) {
      onError((err as Error).message);
    }
  };

  const handleOpenEventsModal = async (doc: IssuedDocumentSummaryDto) => {
    setEventsModalDoc(doc);
    setEventsModalItems([]);
    setLoadingEvents(true);
    try {
      const res = await comptaApi.listDocumentEvents(doc.id);
      setEventsModalItems(res.events);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setLoadingEvents(false);
    }
  };

  const handleOpenReviseModal = async (doc: IssuedDocumentSummaryDto) => {
    setReviseModalDoc(doc);
    setRevisionReason('');
    setRevisionVersionId(doc.templateVersionId);
    reviseIdempotencyRef.current = null;
  };

  const handleConfirmRevision = async () => {
    if (!reviseModalDoc) return;
    const reason = revisionReason.trim();
    if (reason.length < 3) {
      onError('أدخل سبب التصحيح (3 أحرف على الأقل) لتوثيق سلسلة المراجعة.');
      return;
    }

    const sig = `${reviseModalDoc.id}:${revisionVersionId}:${reason}`;
    if (!reviseIdempotencyRef.current || reviseIdempotencyRef.current.signature !== sig) {
      reviseIdempotencyRef.current = { signature: sig, key: crypto.randomUUID() };
    }

    setRevising(true);
    try {
      const revised = await comptaApi.reviseDocument(reviseModalDoc.id, {
        templateVersionId: revisionVersionId || undefined,
        revisionReason: reason,
        idempotencyKey: reviseIdempotencyRef.current.key,
      });
      reviseIdempotencyRef.current = null;
      setReviseModalDoc(null);
      setLastIssuedNotice({
        documentNumber: revised.documentNumber,
        sha256: revised.sha256,
        id: revised.id,
      });
      setStatusMessage(`تم استبدال الوثيقة وإصدار النسخة المصححة ${revised.documentNumber}.`);
      await loadArchive(archiveFilterType || undefined);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setRevising(false);
    }
  };

  const selectedTemplate = templates.find((t) => t.id === selectedTemplateId) ?? null;

  return (
    <div className="space-y-4">
      {/* Sub-navigation + Issued notice banner */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl px-4 py-3 flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => setActiveSubTab('studio')}
            className={`px-3.5 py-1.5 rounded-lg text-xs font-bold transition-colors ${
              activeSubTab === 'studio'
                ? 'bg-[#203A5C] text-white'
                : 'bg-slate-100 text-[#475569] hover:bg-slate-200'
            }`}
          >
            محرر القوالب وإصدار PDF
          </button>
          <button
            type="button"
            onClick={() => {
              setActiveSubTab('archive');
              void loadArchive(archiveFilterType || undefined);
            }}
            className={`inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg text-xs font-bold transition-colors ${
              activeSubTab === 'archive'
                ? 'bg-[#203A5C] text-white'
                : 'bg-slate-100 text-[#475569] hover:bg-slate-200'
            }`}
          >
            <ShieldCheck className="w-3.5 h-3.5" />
            أرشيف الوثائق الصادرة ({issuedDocs.length})
          </button>
        </div>

        <div className="text-[11px] text-[#475569]">
          المحرك الرسمي للوثائق الصادرة: <strong className="text-[#1F2937]">PDF محلي فقط</strong> مع بصمة{' '}
          <span dir="ltr">{isolateLtr('SHA-256')}</span> وأرشفة غير قابلة للتعديل.
        </div>
      </div>

      {lastIssuedNotice && (
        <div className="bg-emerald-50 border border-emerald-200 rounded-xl px-4 py-3 flex flex-wrap items-center justify-between gap-3 text-xs">
          <div className="flex items-center gap-2 text-emerald-900">
            <FileCheck2 className="w-4 h-4 text-emerald-700 shrink-0" />
            <span>
              أُصدرت الوثيقة الرسمية{' '}
              <strong dir="ltr" className="font-mono">{isolateLtr(lastIssuedNotice.documentNumber)}</strong>{' '}
              وحُفظت في الأرشيف. البصمة:{' '}
              <span dir="ltr" className="font-mono text-[11px]" title={lastIssuedNotice.sha256}>
                {isolateLtr(`${lastIssuedNotice.sha256.slice(0, 16)}…`)}
              </span>
            </span>
          </div>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void handleDownloadArchivedPdf(lastIssuedNotice.id, lastIssuedNotice.documentNumber)}
              className="inline-flex items-center gap-1 px-3 py-1.5 rounded-lg bg-emerald-700 hover:bg-emerald-800 text-white font-semibold"
            >
              <Download className="w-3.5 h-3.5" />
              تحميل PDF الرسمي
            </button>
            <button
              type="button"
              onClick={() => setLastIssuedNotice(null)}
              className="p-1 text-emerald-700 hover:bg-emerald-100 rounded"
              aria-label="إخفاء"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          </div>
        </div>
      )}

      {activeSubTab === 'studio' ? (
        <>
          {/* Context & Generation Bar */}
          <div className="bg-white border border-[#E2E8F0] rounded-xl p-4 flex flex-wrap items-end gap-3">
            <div>
              <label className="block text-xs font-semibold text-[#475569] mb-1">نوع الوثيقة المقنّنة</label>
              <select
                value={docType}
                onChange={(e) => {
                  const nextType = e.target.value;
                  setDocType(nextType);
                  setTargetId('');
                  revokePreviewUrl(previewPdfUrl);
                  setPreviewPdfUrl(null);
                  setPreviewPdfBlob(null);
                  const matchingTpl = templates.find((t) => t.code === nextType);
                  if (matchingTpl && !isNewTemplate) {
                    void handleSelectTemplate(matchingTpl);
                  } else {
                    const spec = catalog.find((c) => c.documentType === nextType);
                    if (spec) {
                      setVersionTitle(spec.displayName);
                      setPaperSize(spec.defaultPaperSize);
                      setOrientation(spec.defaultOrientation);
                      setComponentsJson(prettyJson(spec.defaultComponentsJson));
                    }
                  }
                }}
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white min-w-[210px]"
              >
                {docTypeChoices.map((c) => (
                  <option key={c.value} value={c.value}>
                    {c.label}
                  </option>
                ))}
              </select>
            </div>

            {activeDocMeta?.requiresAccountCode ? (
              <div>
                <label className="block text-xs font-semibold text-[#475569] mb-1">حساب الخزينة</label>
                <select
                  value={accountCode}
                  onChange={(e) => {
                    setAccountCode(e.target.value as 'OPN' | 'SDC');
                    revokePreviewUrl(previewPdfUrl);
                    setPreviewPdfUrl(null);
                  }}
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                >
                  <option value="OPN">OPN — حساب المكتب</option>
                  <option value="SDC">SDC — حساب الودائع والزبائن</option>
                </select>
              </div>
            ) : activeDocMeta?.requiresTargetId ? (
              <div>
                <label className="block text-xs font-semibold text-[#475569] mb-1">السجل المستهدف</label>
                <select
                  value={targetId}
                  onChange={(e) => {
                    setTargetId(e.target.value);
                    revokePreviewUrl(previewPdfUrl);
                    setPreviewPdfUrl(null);
                  }}
                  className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white min-w-[230px]"
                >
                  <option value="">اختر {activeDocMeta.label}...</option>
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
              onClick={() => void handlePreviewPdf()}
              disabled={previewing}
              className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg border border-[#203A5C] text-[#203A5C] hover:bg-blue-50 text-xs font-semibold disabled:opacity-50"
            >
              <Eye className="w-3.5 h-3.5" />
              {previewing ? 'جاري توليد المعاينة...' : 'معاينة PDF (مسودة)'}
            </button>

            <button
              type="button"
              onClick={() => void handleIssueOfficial()}
              disabled={issuing || !approvedVersion}
              title={!approvedVersion ? 'اعتمد نسخة قالب أولاً لإتاحة الإصدار الرسمي' : undefined}
              className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-40"
            >
              <FileCheck2 className="w-3.5 h-3.5" />
              {issuing ? 'جاري الإصدار والأرشفة...' : 'إصدار رسمي PDF'}
            </button>
          </div>

          <div className="grid grid-cols-1 lg:grid-cols-[285px_1fr] gap-4">
            {/* Template Library */}
            <div className="bg-white border border-[#E2E8F0] rounded-xl overflow-hidden self-start">
              <div className="flex items-center justify-between px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC]">
                <h3 className="text-sm font-bold text-[#1F2937]">مكتبة القوالب</h3>
                <button
                  type="button"
                  onClick={startNewTemplate}
                  className="inline-flex items-center gap-1 text-xs font-semibold text-[#203A5C] hover:underline"
                >
                  <FilePlus2 className="w-3.5 h-3.5" />
                  جديد
                </button>
              </div>
              <div className="max-h-[540px] overflow-y-auto">
                {templates.length === 0 ? (
                  <div className="p-4 text-xs text-[#64748B]">لا توجد قوالب بعد.</div>
                ) : (
                  templates.map((t) => (
                    <button
                      key={t.id}
                      type="button"
                      onClick={() => void handleSelectTemplate(t)}
                      className={`w-full text-right px-4 py-3 border-b border-slate-100 transition-colors ${
                        selectedTemplateId === t.id && !isNewTemplate
                          ? 'bg-blue-50/70 border-r-2 border-r-[#203A5C]'
                          : 'hover:bg-slate-50'
                      }`}
                    >
                      <div className="flex items-center gap-2">
                        <FileType2 className="w-3.5 h-3.5 text-[#203A5C] shrink-0" />
                        <span className="text-xs font-bold text-[#1F2937] truncate">{t.name}</span>
                      </div>
                      <div className="flex items-center gap-2 mt-1 text-[10px] text-[#64748B]">
                        <span className="px-1.5 py-0.5 rounded bg-slate-100 border border-slate-200">
                          {CATEGORY_LABELS[t.category] ?? t.category}
                        </span>
                        <span dir="ltr">{isolateLtr(t.code)}</span>
                        <span>{t.paperSize === 'A5' ? 'A5' : 'A4'}</span>
                      </div>
                    </button>
                  ))
                )}
              </div>
            </div>

            {/* Versioned AST Editor & PDF Preview */}
            <div className="space-y-4 min-w-0">
              <div className="bg-white border border-[#E2E8F0] rounded-xl p-4 space-y-3">
                <div className="flex items-center justify-between gap-2 flex-wrap">
                  <h3 className="text-sm font-bold text-[#1F2937]">
                    <Pencil className="w-3.5 h-3.5 inline ml-1" />
                    {isNewTemplate ? 'إنشاء قالب جديد (AST مقنّن)' : `إصدارات وبنية القالب: ${selectedTemplate?.name ?? ''}`}
                  </h3>
                  <div className="text-[11px] text-[#64748B]">{statusMessage}</div>
                </div>

                {/* Versions strip for existing template */}
                {!isNewTemplate && (
                  <div className="border border-slate-200 rounded-lg p-3 bg-[#F8FAFC] space-y-2">
                    <div className="flex items-center justify-between gap-2 flex-wrap">
                      <span className="text-xs font-bold text-[#1F2937]">النسخ المحفوظة للقالب</span>
                      {selectedVersion?.status === 'Draft' && (
                        <button
                          type="button"
                          onClick={() => void handleApproveVersion(selectedVersion)}
                          disabled={approvingVersion}
                          className="inline-flex items-center gap-1 px-3 py-1 rounded-lg bg-emerald-700 hover:bg-emerald-800 text-white text-[11px] font-semibold disabled:opacity-50"
                        >
                          <CheckCircle2 className="w-3.5 h-3.5" />
                          {approvingVersion ? 'جاري الاعتماد...' : `اعتماد النسخة v${selectedVersion.versionNumber} للإصدار الرسمي`}
                        </button>
                      )}
                    </div>
                    {versions.length === 0 ? (
                      <div className="text-[11px] text-[#64748B]">لا توجد نسخ AST محفوظة لهذا القالب بعد.</div>
                    ) : (
                      <div className="flex flex-wrap gap-2">
                        {versions.map((v) => {
                          const meta = VERSION_STATUS_META[v.status];
                          const isSelected = selectedVersionId === v.id;
                          return (
                            <button
                              key={v.id}
                              type="button"
                              onClick={() => applyVersionToEditor(v)}
                              className={`px-2.5 py-1.5 rounded-lg border text-xs flex items-center gap-1.5 transition-colors ${
                                isSelected
                                  ? 'border-[#203A5C] bg-white ring-1 ring-[#203A5C]'
                                  : 'border-slate-200 bg-white hover:bg-slate-50'
                              }`}
                            >
                              <span dir="ltr" className="font-mono font-bold">v{v.versionNumber}</span>
                              <span className={`px-1.5 py-0.5 rounded border text-[10px] font-semibold ${meta.badgeClass}`}>
                                {meta.label}
                              </span>
                            </button>
                          );
                        })}
                      </div>
                    )}
                  </div>
                )}

                {isNewTemplate && (
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 bg-blue-50/40 border border-blue-100 rounded-lg p-3">
                    <div>
                      <label className="block text-[11px] font-semibold text-[#475569] mb-1">الرمز الفريد للقالب (إنجليزي)</label>
                      <input
                        type="text"
                        value={newTplCode}
                        onChange={(e) => setNewTplCode(e.target.value)}
                        placeholder="custom-client-letter"
                        dir="ltr"
                        className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs font-mono bg-white"
                      />
                    </div>
                    <div>
                      <label className="block text-[11px] font-semibold text-[#475569] mb-1">اسم القالب في المكتبة</label>
                      <input
                        type="text"
                        value={newTplName}
                        onChange={(e) => setNewTplName(e.target.value)}
                        placeholder="مثال: خطاب رصيد مخصّص"
                        className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                      />
                    </div>
                  </div>
                )}

                <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
                  <div>
                    <label className="block text-[11px] font-semibold text-[#475569] mb-1">عنوان النسخة</label>
                    <input
                      type="text"
                      value={versionTitle}
                      onChange={(e) => setVersionTitle(e.target.value)}
                      className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-[#475569] mb-1">ملاحظات النسخة</label>
                    <input
                      type="text"
                      value={versionNotes}
                      onChange={(e) => setVersionNotes(e.target.value)}
                      placeholder="اختياري..."
                      className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-[#475569] mb-1">مقاس الورق</label>
                    <select
                      value={paperSize}
                      onChange={(e) => setPaperSize(e.target.value as 'A4' | 'A5')}
                      className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                    >
                      <option value="A4">A4</option>
                      <option value="A5">A5</option>
                    </select>
                  </div>
                  <div>
                    <label className="block text-[11px] font-semibold text-[#475569] mb-1">الاتجاه</label>
                    <select
                      value={orientation}
                      onChange={(e) => setOrientation(e.target.value as 'Portrait' | 'Landscape')}
                      className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
                    >
                      <option value="Portrait">طولي</option>
                      <option value="Landscape">عرضي</option>
                    </select>
                  </div>
                </div>

                {/* Component & Allowed Schema Palette */}
                <div className="border-t border-slate-100 pt-3 space-y-2">
                  <div className="flex items-center justify-between flex-wrap gap-2">
                    <span className="text-[11px] font-semibold text-[#475569]">
                      إدراج مكوّن AST أو حقل معتمد (لا يُسمح بأي HTML أو سكربتات):
                    </span>
                    <button
                      type="button"
                      onClick={resetSchemaToDefault}
                      className="inline-flex items-center gap-1 text-[11px] font-semibold text-[#203A5C] hover:underline"
                    >
                      <RotateCcw className="w-3 h-3" />
                      استعادة البنية الافتراضية
                    </button>
                  </div>
                  <div className="flex flex-wrap gap-1.5">
                    <button
                      type="button"
                      onClick={() => appendAstComponent({ kind: 'Heading', level: 2, text: 'عنوان فرعي' })}
                      className="px-2 py-1 rounded-md border border-[#CBD5E1] bg-slate-50 hover:bg-blue-50 text-[11px] text-[#1F2937]"
                    >
                      + عنوان فرعي
                    </button>
                    <button
                      type="button"
                      onClick={() => appendAstComponent({ kind: 'Paragraph', text: 'نص نظامي أو توضيحي.', isEmphasized: false })}
                      className="px-2 py-1 rounded-md border border-[#CBD5E1] bg-slate-50 hover:bg-blue-50 text-[11px] text-[#1F2937]"
                    >
                      + فقرة نصية
                    </button>
                    <button
                      type="button"
                      onClick={() => appendAstComponent({ kind: 'Divider' })}
                      className="px-2 py-1 rounded-md border border-[#CBD5E1] bg-slate-50 hover:bg-blue-50 text-[11px] text-[#1F2937]"
                    >
                      + فاصل خطي
                    </button>
                    <button
                      type="button"
                      onClick={() =>
                        appendAstComponent({
                          kind: 'SignatureBlock',
                          rightLabel: 'الموثّق وختم المكتب',
                          leftLabel: 'تأشيرة المعني',
                          showNotaryName: true,
                        })
                      }
                      className="px-2 py-1 rounded-md border border-[#CBD5E1] bg-slate-50 hover:bg-blue-50 text-[11px] text-[#1F2937]"
                    >
                      + كتلة التوقيع
                    </button>
                    {currentSpec?.allowedFields.map((f) => (
                      <button
                        key={f.key}
                        type="button"
                        onClick={() => appendFieldComponent(f.key, f.label)}
                        title={f.key}
                        className="px-2 py-1 rounded-md border border-blue-200 bg-blue-50/50 hover:bg-blue-100 text-[11px] text-[#203A5C]"
                      >
                        + حقل: {f.label}
                      </button>
                    ))}
                    {currentSpec?.allowedDatasets.map((d) => (
                      <button
                        key={d.datasetKey}
                        type="button"
                        onClick={() => appendDatasetTable(d.datasetKey, d.label)}
                        title={d.datasetKey}
                        className="px-2 py-1 rounded-md border border-emerald-200 bg-emerald-50/60 hover:bg-emerald-100 text-[11px] text-emerald-800"
                      >
                        + جدول: {d.label}
                      </button>
                    ))}
                  </div>
                </div>

                <div>
                  <label className="block text-[11px] font-semibold text-[#475569] mb-1">
                    مخطط مكوّنات القالب (AST JSON مقنّن)
                  </label>
                  <textarea
                    value={componentsJson}
                    onChange={(e) => setComponentsJson(e.target.value)}
                    dir="ltr"
                    spellCheck={false}
                    rows={12}
                    className="w-full px-3 py-2 border border-[#CBD5E1] rounded-lg text-xs font-mono leading-relaxed bg-white focus:outline-none focus:border-[#203A5C] focus:ring-2 focus:ring-[#203A5C]/20"
                  />
                </div>

                <div className="flex items-center gap-3 flex-wrap pt-1">
                  <div className="flex-1 text-[11px] text-[#64748B]">
                    التعديل يُنشئ دائماً مسودة جديدة ولا يغيّر النسخ المعتمدة أو الوثائق الصادرة سابقاً.
                  </div>
                  <button
                    type="button"
                    onClick={() => void handleSaveDraftVersion()}
                    disabled={savingVersion}
                    className="inline-flex items-center gap-1.5 h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold disabled:opacity-50"
                  >
                    <Save className="w-3.5 h-3.5" />
                    {savingVersion ? 'جاري الحفظ...' : 'حفظ كنسخة مسودة جديدة'}
                  </button>
                  {selectedTemplateId && !isNewTemplate && (
                    <button
                      type="button"
                      onClick={() => void handleDeleteTemplate()}
                      className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-red-300 text-red-700 text-xs font-semibold hover:bg-red-50"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                      حذف القالب
                    </button>
                  )}
                </div>
              </div>

              {/* PDF Preview Pane */}
              <div className="bg-white border border-[#E2E8F0] rounded-xl overflow-hidden">
                <div className="px-4 py-2.5 border-b border-[#E2E8F0] bg-[#F8FAFC] flex items-center justify-between flex-wrap gap-2">
                  <h3 className="text-sm font-bold text-[#1F2937]">
                    معاينة PDF المباشرة ({paperSize} — {orientation === 'Landscape' ? 'عرضي' : 'طولي'})
                  </h3>
                  <div className="flex items-center gap-2">
                    {previewPdfBlob && (
                      <button
                        type="button"
                        onClick={() => downloadBlobFile(previewPdfBlob, previewFileName)}
                        className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-[#CBD5E1] text-[11px] font-semibold text-[#1F2937] hover:bg-white"
                      >
                        <Download className="w-3 h-3" />
                        حفظ مسودة المعاينة PDF
                      </button>
                    )}
                    <span className="text-[10px] text-[#94A3B8]">
                      {previewPdfUrl ? 'مولّدة بمحرك QuestPDF المحلي (نسخة معاينة)' : 'اضغط «معاينة PDF» لعرض النتيجة'}
                    </span>
                  </div>
                </div>

                {previewWarnings.length > 0 && (
                  <div className="px-4 py-2 bg-amber-50 border-b border-amber-200 text-[11px] text-amber-900">
                    <strong>تنبيهات التحقق:</strong> {previewWarnings.join(' | ')}
                  </div>
                )}

                {previewPdfUrl ? (
                  <iframe
                    title="معاينة PDF للوثيقة"
                    src={previewPdfUrl}
                    className="w-full h-[640px] border-0 bg-[#EEF1F5]"
                  />
                ) : (
                  <div className="h-[300px] flex items-center justify-center text-xs text-[#94A3B8]">
                    لا توجد معاينة PDF حالياً — اختر السجل المستهدف ثم اضغط «معاينة PDF (مسودة)».
                  </div>
                )}
              </div>
            </div>
          </div>
        </>
      ) : (
        /* Immutable Archive Tab */
        <div className="bg-white border border-[#E2E8F0] rounded-xl overflow-hidden">
          <div className="px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC] flex flex-wrap items-center justify-between gap-3">
            <div>
              <h3 className="text-sm font-bold text-[#1F2937]">أرشيف الوثائق الرسمية الصادرة (PDF غير قابل للتعديل)</h3>
              <p className="text-[11px] text-[#64748B]">
                كل وثيقة مخزّنة ببايتات PDF النهائية وبصمة SHA-256 ولقطة بياناتها ولا تُستبدل إلا عبر سلسلة تصحيح موثقة.
              </p>
            </div>
            <div className="flex items-center gap-2">
              <select
                value={archiveFilterType}
                onChange={(e) => {
                  const val = e.target.value;
                  setArchiveFilterType(val);
                  void loadArchive(val || undefined);
                }}
                className="h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs bg-white"
              >
                <option value="">كل أنواع الوثائق</option>
                {docTypeChoices.map((c) => (
                  <option key={c.value} value={c.value}>
                    {c.label}
                  </option>
                ))}
              </select>
              <button
                type="button"
                onClick={() => void loadArchive(archiveFilterType || undefined)}
                disabled={loadingArchive}
                className="inline-flex items-center gap-1 h-9 px-3 rounded-lg border border-[#CBD5E1] bg-white hover:bg-slate-50 text-xs font-semibold text-[#1F2937]"
              >
                <RefreshCw className={`w-3.5 h-3.5 ${loadingArchive ? 'animate-spin' : ''}`} />
                تحديث
              </button>
            </div>
          </div>

          <div className="overflow-x-auto">
            <table className="w-full text-xs text-right border-collapse">
              <thead>
                <tr className="bg-slate-50 border-b border-[#E2E8F0] text-[#475569]">
                  <th className="py-2.5 px-3 font-semibold">رقم الوثيقة</th>
                  <th className="py-2.5 px-3 font-semibold">النوع</th>
                  <th className="py-2.5 px-3 font-semibold">نسخة القالب</th>
                  <th className="py-2.5 px-3 font-semibold">الحالة</th>
                  <th className="py-2.5 px-3 font-semibold">البصمة SHA-256</th>
                  <th className="py-2.5 px-3 font-semibold">الحجم</th>
                  <th className="py-2.5 px-3 font-semibold">تاريخ الإصدار</th>
                  <th className="py-2.5 px-3 font-semibold">الإجراءات</th>
                </tr>
              </thead>
              <tbody>
                {issuedDocs.length === 0 ? (
                  <tr>
                    <td colSpan={8} className="py-10 text-center text-[#94A3B8]">
                      لا توجد وثائق رسمية صادرة في الأرشيف بعد.
                    </td>
                  </tr>
                ) : (
                  issuedDocs.map((doc) => {
                    const typeLabel =
                      docTypeChoices.find((c) => c.value === doc.documentType)?.label ?? doc.documentType;
                    return (
                      <tr key={doc.id} className="border-b border-slate-100 hover:bg-slate-50/60">
                        <td className="py-2.5 px-3 font-mono font-bold text-[#203A5C]" dir="ltr">
                          {isolateLtr(doc.documentNumber)}
                        </td>
                        <td className="py-2.5 px-3">{typeLabel}</td>
                        <td className="py-2.5 px-3 font-mono" dir="ltr">
                          v{doc.templateVersionNumber}
                        </td>
                        <td className="py-2.5 px-3">
                          {doc.status === 'Issued' ? (
                            <span className="inline-block px-2 py-0.5 rounded border bg-emerald-50 text-emerald-800 border-emerald-200 font-semibold">
                              صادرة رسمياً
                            </span>
                          ) : (
                            <span className="inline-block px-2 py-0.5 rounded border bg-slate-100 text-slate-700 border-slate-300 font-semibold">
                              مستبدلة بمراجعة
                            </span>
                          )}
                          {doc.revisionReason && (
                            <div className="text-[10px] text-[#64748B] mt-0.5">سبب التصحيح: {doc.revisionReason}</div>
                          )}
                        </td>
                        <td className="py-2.5 px-3 font-mono text-[11px] text-[#475569]" dir="ltr" title={doc.sha256}>
                          {isolateLtr(`${doc.sha256.slice(0, 14)}…`)}
                        </td>
                        <td className="py-2.5 px-3 tabular-nums">
                          {Math.max(1, Math.round(doc.sizeBytes / 1024))} ك.ب
                        </td>
                        <td className="py-2.5 px-3 font-mono text-[11px]" dir="ltr">
                          {formatUnixMs(doc.issuedAtUtcUnixMs)}
                        </td>
                        <td className="py-2.5 px-3">
                          <div className="flex items-center gap-1.5 flex-wrap">
                            <button
                              type="button"
                              onClick={() => void handleDownloadArchivedPdf(doc.id, doc.documentNumber)}
                              className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-[#203A5C] text-[#203A5C] hover:bg-blue-50 font-semibold"
                            >
                              <Download className="w-3 h-3" />
                              تحميل PDF
                            </button>
                            <button
                              type="button"
                              onClick={() => void handleOpenEventsModal(doc)}
                              className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-[#CBD5E1] text-[#475569] hover:bg-slate-100 font-semibold"
                            >
                              <History className="w-3 h-3" />
                              الأحداث
                            </button>
                            {doc.status === 'Issued' && (
                              <button
                                type="button"
                                onClick={() => void handleOpenReviseModal(doc)}
                                className="inline-flex items-center gap-1 px-2.5 py-1 rounded border border-amber-400 text-amber-800 hover:bg-amber-50 font-semibold"
                              >
                                <GitBranch className="w-3 h-3" />
                                تصحيح ومراجعة
                              </button>
                            )}
                          </div>
                        </td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Document Events Audit Modal */}
      {eventsModalDoc && (
        <div className="fixed inset-0 z-50 bg-slate-900/50 flex items-center justify-center p-4" dir="rtl">
          <div className="w-full max-w-2xl bg-white rounded-xl border border-[#E2E8F0] shadow-lg overflow-hidden">
            <div className="px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC] flex items-center justify-between">
              <div className="text-sm font-bold text-[#1F2937]">
                سجل أحداث الوثيقة{' '}
                <span dir="ltr" className="font-mono text-[#203A5C]">{isolateLtr(eventsModalDoc.documentNumber)}</span>
              </div>
              <button
                type="button"
                onClick={() => setEventsModalDoc(null)}
                className="p-1 rounded hover:bg-slate-200 text-[#475569]"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <div className="p-4 max-h-[420px] overflow-y-auto space-y-2">
              {loadingEvents ? (
                <div className="text-xs text-[#64748B] text-center py-6">جاري تحميل سجل الأحداث...</div>
              ) : eventsModalItems.length === 0 ? (
                <div className="text-xs text-[#64748B] text-center py-6">لا توجد أحداث مسجلة.</div>
              ) : (
                eventsModalItems.map((ev) => (
                  <div key={ev.id} className="border border-slate-200 rounded-lg p-2.5 text-xs flex items-start justify-between gap-3">
                    <div>
                      <div className="font-bold text-[#1F2937]">{EVENT_TYPE_LABELS[ev.eventType] ?? ev.eventType}</div>
                      {ev.detail && <div className="text-[#475569] mt-0.5">{ev.detail}</div>}
                    </div>
                    <div className="font-mono text-[11px] text-[#64748B] shrink-0" dir="ltr">
                      {formatUnixMs(ev.occurredAtUtcUnixMs)}
                    </div>
                  </div>
                ))
              )}
            </div>
          </div>
        </div>
      )}

      {/* Revise Document Modal */}
      {reviseModalDoc && (
        <div className="fixed inset-0 z-50 bg-slate-900/50 flex items-center justify-center p-4" dir="rtl">
          <div className="w-full max-w-lg bg-white rounded-xl border border-[#E2E8F0] shadow-lg overflow-hidden">
            <div className="px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC] flex items-center justify-between">
              <div className="text-sm font-bold text-[#1F2937]">
                إصدار نسخة مصححة للوثيقة{' '}
                <span dir="ltr" className="font-mono text-[#203A5C]">{isolateLtr(reviseModalDoc.documentNumber)}</span>
              </div>
              <button
                type="button"
                onClick={() => setReviseModalDoc(null)}
                className="p-1 rounded hover:bg-slate-200 text-[#475569]"
              >
                <X className="w-4 h-4" />
              </button>
            </div>
            <div className="p-4 space-y-3 text-xs">
              <div className="p-2.5 rounded-lg bg-amber-50 border border-amber-200 text-amber-900">
                تبقى الوثيقة الأصلية محفوظة في الأرشيف بحالة «مستبدلة بمراجعة»، وتصدر وثيقة جديدة برقم مستقل مرتبطة بها.
              </div>
              <div>
                <label className="block font-semibold text-[#475569] mb-1">سبب التصحيح (إلزامي)</label>
                <textarea
                  value={revisionReason}
                  onChange={(e) => setRevisionReason(e.target.value)}
                  rows={3}
                  placeholder="اذكر سبب إصدار النسخة المعدلة (مثلاً: تحديث قيد محاسبي أو تعديل بيانات المكتب)..."
                  className="w-full px-3 py-2 border border-[#CBD5E1] rounded-lg bg-white"
                />
              </div>
              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setReviseModalDoc(null)}
                  className="h-9 px-4 rounded-lg border border-[#CBD5E1] text-[#475569] font-semibold hover:bg-slate-50"
                >
                  إلغاء
                </button>
                <button
                  type="button"
                  onClick={() => void handleConfirmRevision()}
                  disabled={revising}
                  className="h-9 px-4 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white font-semibold disabled:opacity-50"
                >
                  {revising ? 'جاري الإصدار...' : 'اعتماد وإصدار النسخة المصححة PDF'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
