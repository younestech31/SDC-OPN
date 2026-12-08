import { BackupSizeWarning } from './BackupSizeWarning.js';
import { RESTORE_OUTCOME_WARNING } from './restoreOutcomeWarning.js';
import React, { useEffect, useRef, useState } from 'react';
import { MAX_RESTORE_BACKUP_BYTES, RESTORE_BACKUP_TOO_LARGE } from '../utils/backupLimits.js';
import { Lock, RotateCcw, ShieldCheck, Upload } from 'lucide-react';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import { isolateLtr, rtlPlaceholder } from '../utils/format.js';

interface PassphraseModalProps {
  databaseExists: boolean;
  onUnlocked: (snapshot: WorkspaceSnapshotDto, message: string) => void;
}

export const PassphraseModal: React.FC<PassphraseModalProps> = ({ databaseExists, onUnlocked }) => {
  const [restoreMode, setRestoreMode] = useState(false);
  const [restoreOutcomeUnknown, setRestoreOutcomeUnknown] = useState(false);
  const [passphrase, setPassphrase] = useState('');
  const [confirmPassphrase, setConfirmPassphrase] = useState('');
  const [selectedFile, setSelectedFile] = useState<{ name: string; base64: string } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const fileSelection = useRef(0);
  const submitInFlight = useRef(false);

  useEffect(() => () => { fileSelection.current++; }, []);

  const creating = !databaseExists && !restoreMode && !restoreOutcomeUnknown;

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file || submitting) return;
    e.currentTarget.value = ''; // allow selecting the same file again after a failed read
    const selection = ++fileSelection.current;
    setSelectedFile(null);
    setRestoreMode(true);
    setPassphrase('');
    setConfirmPassphrase('');
    setError(null);
    if (file.size > MAX_RESTORE_BACKUP_BYTES) {
      setError(RESTORE_BACKUP_TOO_LARGE);
      return;
    }
    const reader = new FileReader();
    const fail = () => {
      if (selection !== fileSelection.current) return;
      setSelectedFile(null);
      setError('تعذرت قراءة ملف النسخة الاحتياطية؛ اختر الملف مجدداً.');
    };
    reader.onload = () => {
      if (selection !== fileSelection.current) return;
      if (typeof reader.result !== 'string' || !reader.result.includes(',')) return fail();
      const base64 = reader.result.slice(reader.result.indexOf(',') + 1);
      setSelectedFile({ name: file.name, base64 });
    };
    reader.onerror = fail;
    reader.onabort = fail;
    try { reader.readAsDataURL(file); } catch { fail(); }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (submitting || submitInFlight.current) return;
    setError(null);
    if (passphrase.length < 12) {
      setError('يجب أن تتكون عبارة المرور من 12 محرفاً على الأقل.');
      return;
    }
    if (creating && passphrase !== confirmPassphrase) {
      setError('عبارتا المرور غير متطابقتين.');
      return;
    }
    if (restoreMode && !selectedFile) {
      setError('يرجى اختيار ملف النسخة الاحتياطية المشفرة أولاً.');
      return;
    }

    submitInFlight.current = true;
    setSubmitting(true);
    try {
      if (restoreMode && selectedFile) {
        const res = await comptaApi.restoreBackup(passphrase, selectedFile.base64);
        setSessionToken(res.token);
        onUnlocked(
          res.snapshot,
          `تمت استعادة النسخة الاحتياطية المشفرة (${selectedFile.name}) وفحص سلامتها بنجاح.`
        );
      } else if (creating) {
        const res = await comptaApi.initDatabase(passphrase);
        setSessionToken(res.token);
        onUnlocked(res.snapshot, 'تم إنشاء قاعدة البيانات المحلية المشفرة بنجاح.');
      } else {
        const res = await comptaApi.unlockDatabase(passphrase);
        setSessionToken(res.token);
        onUnlocked(res.snapshot, 'تم فتح قاعدة البيانات المحلية المشفرة بنجاح.');
      }
    } catch (err) {
      if (restoreMode) {
        // The response may have been lost after restore committed. Discard
        // the selected file so a retry cannot happen by another submit.
        fileSelection.current++;
        setSessionToken(null);
        setRestoreMode(false);
        setRestoreOutcomeUnknown(true);
        setSelectedFile(null);
        setPassphrase('');
        setConfirmPassphrase('');
        setError(RESTORE_OUTCOME_WARNING);
      } else {
        setError(err instanceof Error ? err.message : 'فشل التحقق من عبارة المرور.');
      }
    } finally {
      submitInFlight.current = false;
      setSubmitting(false);
    }
  };

  return (
    <div className="min-h-screen bg-[#F3F5F8] flex items-center justify-center p-4" dir="rtl">
      <div className="w-full max-w-md bg-white border border-[#E2E8F0] rounded-xl p-6 shadow-sm">
        <div className="flex items-center gap-3 pb-4 mb-4 border-b border-[#E2E8F0]">
          <div className="w-10 h-10 rounded-lg bg-[#203A5C] text-white flex items-center justify-center shrink-0">
            {restoreMode ? <RotateCcw className="w-5 h-5" /> : <Lock className="w-5 h-5" />}
          </div>
          <div>
            <h1 className="text-lg font-bold text-[#1F2937]">ComptaOPN — قاعدة البيانات المحلية المشفّرة</h1>
            <p className="text-xs text-[#64748B]">تشفير كامل لصفحات القاعدة محلياً (SQLite3MC / SQLCipher v4 — .NET 10)</p>
          </div>
        </div>

        <p className="text-sm text-[#4B5563] leading-relaxed mb-4">
          {restoreMode
            ? selectedFile
              ? `أدخل عبارة مرور النسخة الاحتياطية المحددة (${isolateLtr(selectedFile.name)}). لا تنشئ عبارة مرور جديدة. إذا اختلفت عبارة النسخة عن عبارة القاعدة الموجودة، افتح القاعدة أولاً بعبارتها الحالية ثم استعد النسخة من قائمة النسخ الاحتياطي.`
              : 'انتظر اكتمال قراءة النسخة الاحتياطية أو اختر الملف مجدداً.'
            : creating
              ? 'هذه أول مرة. أنشئ عبارة مرور قوية لا تقل عن 12 محرفاً، واحتفظ بها في مكان آمن. لا يمكن استعادة البيانات إذا فُقدت.'
              : 'أدخل عبارة المرور لفتح قاعدة البيانات المشفّرة الموجودة على هذا الجهاز.'}
        </p>

        {restoreMode && <BackupSizeWarning />}

        {error && (
          <div className="mb-4 rounded-lg border border-red-300 bg-red-50 px-3 py-2.5 text-sm text-red-800">
            {error}
          </div>
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="block text-sm font-semibold text-[#1F2937] mb-1.5">عبارة المرور</label>
            <input
              type="password"
              dir="ltr"
              autoFocus
              value={passphrase}
              onChange={(e) => setPassphrase(e.target.value)}
              placeholder={rtlPlaceholder('12 محرفاً على الأقل...')}
              className="w-full h-10 px-3 border border-[#CBD5E1] rounded-lg text-sm bg-white focus:outline-none focus:border-[#203A5C] ltr-input"
              required
            />
          </div>

          {creating && (
            <div>
              <label className="block text-sm font-semibold text-[#1F2937] mb-1.5">تأكيد عبارة المرور</label>
              <input
                type="password"
                dir="ltr"
                value={confirmPassphrase}
                onChange={(e) => setConfirmPassphrase(e.target.value)}
                placeholder={rtlPlaceholder('أعد إدخال عبارة المرور...')}
                className="w-full h-10 px-3 border border-[#CBD5E1] rounded-lg text-sm bg-white focus:outline-none focus:border-[#203A5C] ltr-input"
                required
              />
            </div>
          )}

          <p className="text-xs text-[#64748B] flex items-center gap-1.5">
            <ShieldCheck className="w-4 h-4 text-[#B68A4B] shrink-0" />
            <span>لا تُحفَظ عبارة المرور في ملف إعدادات أو في المتصفح. ستحتاج إلى إدخالها عند كل تشغيل.</span>
          </p>

          <div className="flex flex-wrap items-center justify-between gap-2 pt-2">
            <label className="inline-flex items-center gap-1.5 px-3 py-2 text-xs font-semibold rounded-lg border border-[#CBD5E1] bg-white text-[#1F2937] hover:bg-slate-50 cursor-pointer whitespace-nowrap shrink-0">
              <Upload className="w-3.5 h-3.5" />
              <span>{restoreMode ? 'تغيير ملف النسخة' : 'استعادة نسخة احتياطية'}</span>
              <input type="file" accept=".enc,.db,.db.enc" className="hidden" disabled={submitting} onChange={handleFileChange} />
            </label>

            <div className="flex items-center gap-2">
              {restoreMode && (
                <button
                  type="button"
                  disabled={submitting}
                  onClick={() => {
                    fileSelection.current++;
                    setRestoreMode(false);
                    setSelectedFile(null);
                    setError(null);
                  }}
                  className="px-3 py-2 text-xs font-semibold rounded-lg border border-[#CBD5E1] bg-white text-[#475569] hover:bg-slate-50 whitespace-nowrap shrink-0"
                >
                  رجوع
                </button>
              )}
              <button
                type="submit"
                disabled={submitting || (restoreMode && !selectedFile)}
                className="px-5 py-2 text-sm font-semibold rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white disabled:opacity-50 whitespace-nowrap shrink-0"
              >
                {submitting ? 'جاري التحقق...' : restoreMode ? 'تأكيد الاستعادة' : creating ? 'إنشاء وفتح القاعدة' : 'فتح القاعدة'}
              </button>
            </div>
          </div>
        </form>
      </div>
    </div>
  );
};
