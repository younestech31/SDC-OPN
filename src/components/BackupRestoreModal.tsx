import { BackupSizeWarning } from './BackupSizeWarning.js';
import { MAX_RESTORE_BACKUP_BYTES, RESTORE_BACKUP_TOO_LARGE } from '../utils/backupLimits.js';
import React, { useEffect, useRef, useState } from 'react';
import { Download, RotateCcw, ShieldAlert, X } from 'lucide-react';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import { formatInteger, isolateLtr, rtlPlaceholder } from '../utils/format.js';
import { CodeValue } from './BidiPrimitives.js';
import { useDialogFocus } from './hooks/useDialogFocus.js';

interface BackupRestoreModalProps {
  onClose: () => void;
  onRestored: (snapshot: WorkspaceSnapshotDto, message: string) => void;
  onRestoreUncertain: () => void;
}

export const BackupRestoreModal: React.FC<BackupRestoreModalProps> = ({ onClose, onRestored, onRestoreUncertain }) => {
  const [exporting, setExporting] = useState(false);
  const [exportResult, setExportResult] = useState<{
    fileName: string;
    sizeBytes: number;
    sha256: string;
  } | null>(null);

  const [restoreFile, setRestoreFile] = useState<{ name: string; base64: string } | null>(null);
  const [restorePassphrase, setRestorePassphrase] = useState('');
  const [confirmRestore, setConfirmRestore] = useState(false);
  const [restoring, setRestoring] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fileSelection = useRef(0);
  const restoreInFlight = useRef(false);
  const dialogRef = useRef<HTMLDivElement>(null);
  const canClose = () => !restoring && !restoreInFlight.current;
  const closeDialog = () => { if (canClose()) onClose(); };
  useDialogFocus(dialogRef, closeDialog, canClose);

  useEffect(() => () => { fileSelection.current++; }, []);

  const handleExport = async () => {
    setError(null);
    setExporting(true);
    try {
      const result = await comptaApi.exportBackup();
      const binary = Uint8Array.from(atob(result.base64Content), (c) => c.charCodeAt(0));
      const blob = new Blob([binary], { type: 'application/octet-stream' });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = result.fileName;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);

      setExportResult({
        fileName: result.fileName,
        sizeBytes: result.sizeBytes,
        sha256: result.sha256,
      });
    } catch (err) {
      setError(err instanceof Error ? err.message : 'فشل إنشاء النسخة الاحتياطية المشفرة.');
    } finally {
      setExporting(false);
    }
  };

  const handleFileSelect = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file || restoring) return;
    e.currentTarget.value = ''; // allow selecting the same file again after a failed read
    const selection = ++fileSelection.current;
    setRestoreFile(null);
    setConfirmRestore(false);
    setError(null);
    if (file.size > MAX_RESTORE_BACKUP_BYTES) {
      setError(RESTORE_BACKUP_TOO_LARGE);
      return;
    }
    const reader = new FileReader();
    const fail = () => {
      if (selection !== fileSelection.current) return;
      setRestoreFile(null);
      setError('تعذرت قراءة ملف النسخة الاحتياطية؛ اختر الملف مجدداً.');
    };
    reader.onload = () => {
      if (selection !== fileSelection.current) return;
      if (typeof reader.result !== 'string' || !reader.result.includes(',')) return fail();
      const base64 = reader.result.slice(reader.result.indexOf(',') + 1);
      setRestoreFile({ name: file.name, base64 });
    };
    reader.onerror = fail;
    reader.onabort = fail;
    try { reader.readAsDataURL(file); } catch { fail(); }
  };

  const handleRestore = async (e: React.FormEvent) => {
    e.preventDefault();
    if (restoring || restoreInFlight.current) return;
    if (!restoreFile) {
      setError('اختر ملف النسخة الاحتياطية المشفرة أولاً.');
      return;
    }
    if (restorePassphrase.length < 12) {
      setError('يجب إدخال عبارة المرور الخاصة بالنسخة الاحتياطية (12 محرفاً على الأقل).');
      return;
    }
    if (!confirmRestore) {
      setConfirmRestore(true);
      return;
    }
    setError(null);
    restoreInFlight.current = true;
    setRestoring(true);
    try {
      const res = await comptaApi.restoreBackup(restorePassphrase, restoreFile.base64);
      setSessionToken(res.token);
      onRestored(
        res.snapshot,
        `تمت استعادة النسخة الاحتياطية (${restoreFile.name}) بنجاح${
          res.restoreInfo.preservedPreviousPath
            ? ` مع حفظ نسخة رجوع للقاعدة السابقة (${res.restoreInfo.preservedPreviousPath}).`
            : '.'
        }`
      );
      onClose();
    } catch {
      // A response can fail after the database has already been replaced.
      // Do not keep presenting the old snapshot or a ready-to-repeat restore.
      setSessionToken(null);
      setConfirmRestore(false);
      setRestoreFile(null);
      onRestoreUncertain();
    } finally {
      restoreInFlight.current = false;
      setRestoring(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-slate-900/45 flex items-center justify-center p-4" dir="rtl">
      <div ref={dialogRef} role="dialog" aria-modal="true" aria-labelledby="backup-dialog-title" tabIndex={-1} className="w-full max-w-xl bg-white border border-[#E2E8F0] rounded-xl shadow-lg overflow-hidden">
        <div className="flex items-center justify-between px-5 py-4 border-b border-[#E2E8F0] bg-[#F8FAFC]">
          <h2 id="backup-dialog-title" className="text-base font-bold text-[#1F2937]">النسخ الاحتياطي والاستعادة المشفّرة</h2>
          <button
            type="button"
            onClick={closeDialog}
            disabled={restoring}
            className="p-1 rounded-md text-[#64748B] hover:text-[#1F2937] hover:bg-slate-200/60"
            aria-label="إغلاق"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5 space-y-5">
          {error && (
            <div role="alert" className="rounded-lg border border-red-300 bg-red-50 px-3 py-2.5 text-sm text-red-800">{error}</div>
          )}

          {/* Export Section */}
          <div className="border border-[#E2E8F0] rounded-lg p-4 space-y-3">
            <div className="flex items-start justify-between gap-4">
              <div>
                <h3 className="text-sm font-bold text-[#1F2937]">1. إنشاء نسخة احتياطية مشفّرة الآن</h3>
                <p className="text-xs text-[#64748B] mt-1">
                  تبقى النسخة مشفّرة بعبارة المرور الحالية نفسها، مع فحص سلامة SQLite وحساب بصمة SHA-256 قبل التنزيل.
                </p>
              </div>
              <button
                type="button"
                onClick={handleExport}
                disabled={exporting}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white disabled:opacity-50 whitespace-nowrap shrink-0"
              >
                <Download className="w-3.5 h-3.5" />
                <span>{exporting ? 'جاري التصدير...' : 'إنشاء وتنزيل النسخة'}</span>
              </button>
            </div>

            {exportResult && (
              <div className="rounded-lg bg-emerald-50 border border-emerald-200 p-3 text-xs text-emerald-950 space-y-1">
                <div className="font-semibold">
                  تم إنشاء النسخة الاحتياطية المشفّرة بنجاح: <CodeValue value={exportResult.fileName} />
                </div>
                <div className="tabular-nums">الحجم: {formatInteger(exportResult.sizeBytes)} بايت</div>
                <div dir="ltr" className="mono-num break-all text-left">SHA-256: {exportResult.sha256}</div>
              </div>
            )}

            <div className="flex items-start gap-2 rounded-lg bg-amber-50 border border-amber-200 p-2.5 text-xs text-amber-900">
              <ShieldAlert className="w-4 h-4 shrink-0 mt-0.5 text-amber-700" />
              <span>
                تنبيه: احفظ النسخة على وسيط مشفر معتمد داخل مقر المكتب، وافصله عن الحاسوب بعد التحقق. لا تنقل النسخة خارج المقر دون اعتماد. عبارة المرور لا تُضمَّن داخل ملف النسخة.
              </span>
            </div>
          </div>

          {/* Restore Section */}
          <form onSubmit={handleRestore} className="border border-[#E2E8F0] rounded-lg p-4 space-y-3">
            <h3 className="text-sm font-bold text-[#1F2937]">2. استعادة قاعدة البيانات من نسخة احتياطية</h3>
            <p className="text-xs text-[#64748B]">
              يتم فحص التشفير ووجود جداول وأعمدة التطبيق ومخالفات المفاتيح الأجنبية وسلامة SQLite قبل الاستبدال مع الاحتفاظ بنسخة رجوع من القاعدة الحالية. لا يثبت ذلك سلامة جميع القيود والبيانات. أدخل عبارة النسخة وقت إنشائها؛ إذا اختلفت عن عبارة القاعدة، افتح القاعدة أولاً بعبارتها الحالية.
            </p>

            <BackupSizeWarning />
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label htmlFor="restore-backup-file" className="block text-xs font-semibold text-[#1F2937] mb-1">ملف النسخة (.db.enc)</label>
                <input
                  id="restore-backup-file"
                  type="file"
                  accept=".enc,.db,.db.enc"
                  disabled={restoring}
                  onChange={handleFileSelect}
                  className="block w-full text-xs text-[#475569] file:ml-2 file:py-1.5 file:px-3 file:rounded-md file:border file:border-[#CBD5E1] file:bg-slate-50 file:text-xs file:font-semibold file:text-[#1F2937] hover:file:bg-slate-100"
                />
              </div>
              <div>
                <label htmlFor="restore-backup-passphrase" className="block text-xs font-semibold text-[#1F2937] mb-1">عبارة مرور النسخة</label>
                <input
                  id="restore-backup-passphrase"
                  type="password"
                  dir="ltr"
                  value={restorePassphrase}
                  onChange={(e) => {
                    setRestorePassphrase(e.target.value);
                    setConfirmRestore(false);
                  }}
                  placeholder={rtlPlaceholder('أدخل عبارة المرور...')}
                  className="w-full h-9 px-2.5 border border-[#CBD5E1] rounded-lg text-xs focus:outline-none focus:border-[#203A5C] ltr-input"
                />
              </div>
            </div>

            {confirmRestore && (
              <div className="rounded-lg bg-amber-50 border border-amber-300 p-2.5 text-xs text-amber-950 font-medium">
                تأكيد نهائي: سيتم فحص النسخة ({isolateLtr(restoreFile?.name)}) واستبدال القاعدة الحالية مع حفظ نسخة رجوع. اضغط مجدداً للتنفيذ.
              </div>
            )}

            <div className="flex justify-end">
              <button
                type="submit"
                disabled={restoring || !restoreFile}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-lg border border-[#B68A4B] bg-[#B68A4B] hover:bg-[#9E753C] text-white disabled:opacity-50 whitespace-nowrap shrink-0"
              >
                <RotateCcw className="w-3.5 h-3.5" />
                <span>{restoring ? 'جاري الاستعادة...' : confirmRestore ? 'تأكيد تنفيذ الاستعادة' : 'فحص واستعادة النسخة'}</span>
              </button>
            </div>
          </form>
        </div>
      </div>
    </div>
  );
};
