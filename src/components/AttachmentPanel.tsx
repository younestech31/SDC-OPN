import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Download, Paperclip, Trash2, Upload } from 'lucide-react';
import { comptaApi } from '../api/client.js';
import type { AttachmentDto } from '../types/compta.js';

const MAX_SIZE_BYTES = 25 * 1024 * 1024;
const ALLOWED_TYPES: Record<string, string> = {
  'application/pdf': 'PDF',
  'image/png': 'PNG',
  'image/jpeg': 'JPEG',
  'image/webp': 'WebP',
};

interface Props {
  linkedType: string;
  linkedId: string;
  onError: (err: string) => void;
}

function formatSize(sizeBytes: number): string {
  if (sizeBytes < 1024) return `${sizeBytes} بايت`;
  if (sizeBytes < 1024 * 1024) return `${(sizeBytes / 1024).toFixed(1)} ك.ب`;
  return `${(sizeBytes / (1024 * 1024)).toFixed(1)} م.ب`;
}

async function toBase64(file: File): Promise<string> {
  const bytes = new Uint8Array(await file.arrayBuffer());
  let binary = '';
  const chunkSize = 0x8000;
  for (let i = 0; i < bytes.length; i += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunkSize));
  }
  return btoa(binary);
}

/**
 * Attachment uploader/list for one linked entity (SEC-06b).
 * Client-side checks mirror the API-layer validator; the server remains the
 * authority (type whitelist + magic bytes + size + sanitized names).
 */
export function AttachmentPanel(props: Props) {
  // A different linked entity must never reuse the previous entity's state,
  // even for the render before effects run or while requests are in flight.
  return <AttachmentPanelForEntity key={JSON.stringify([props.linkedType, props.linkedId])} {...props} />;
}

function AttachmentPanelForEntity({ linkedType, linkedId, onError }: Props) {
  const [items, setItems] = useState<AttachmentDto[]>([]);
  const [busy, setBusy] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const mountedRef = useRef(false);
  const refreshSequence = useRef(0);

  const refresh = useCallback(async () => {
    if (!mountedRef.current) return;
    const sequence = ++refreshSequence.current;
    try {
      const res = await comptaApi.listAttachments(linkedType, linkedId);
      if (mountedRef.current && refreshSequence.current === sequence) setItems(res.attachments);
    } catch (err) {
      if (mountedRef.current && refreshSequence.current === sequence)
        onError(err instanceof Error ? err.message : 'تعذر تحميل المرفقات.');
    }
  }, [linkedType, linkedId, onError]);

  useEffect(() => {
    mountedRef.current = true;
    void refresh();
    return () => {
      mountedRef.current = false;
      refreshSequence.current++;
    };
  }, [refresh]);

  const handleUpload = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;

    if (file.size > MAX_SIZE_BYTES) {
      onError('حجم الملف يتجاوز الحد الأقصى 25 ميغابايت.');
      return;
    }
    if (!ALLOWED_TYPES[file.type]) {
      onError('نوع الملف غير مسموح؛ المسموح: PDF أو PNG أو JPEG أو WebP.');
      return;
    }

    setBusy(true);
    try {
      await comptaApi.createAttachment({
        linkedType,
        linkedId,
        fileName: file.name,
        contentType: file.type,
        contentBase64: await toBase64(file),
      });
      await refresh();
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر رفع المرفق.');
    } finally {
      setBusy(false);
    }
  };

  const handleDownload = async (item: AttachmentDto) => {
    setBusy(true);
    try {
      const blob = await comptaApi.getAttachmentContent(item.id);
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = item.fileName;
      anchor.click();
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000);
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر تنزيل المرفق.');
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async (item: AttachmentDto) => {
    if (!window.confirm(`هل تريد حذف المرفق «${item.fileName}»؟`)) return;
    setBusy(true);
    try {
      await comptaApi.deleteAttachment(item.id);
      await refresh();
    } catch (err) {
      onError(err instanceof Error ? err.message : 'تعذر حذف المرفق.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="rounded-lg border border-slate-200 bg-slate-50/60 p-3 space-y-2">
      <div className="flex items-center justify-between gap-2">
        <p className="text-xs font-bold text-[#475569] flex items-center gap-1.5">
          <Paperclip aria-hidden="true" className="w-3.5 h-3.5" />
          المرفقات ({items.length})
        </p>
        <button
          type="button"
          disabled={busy}
          onClick={() => inputRef.current?.click()}
          className="inline-flex items-center gap-1 h-7 px-2.5 rounded-lg border border-[#203A5C] text-[#203A5C] text-[11px] font-semibold disabled:opacity-40 hover:bg-blue-50"
        >
          <Upload aria-hidden="true" className="w-3 h-3" />
          رفع مرفق
        </button>
        <input
          ref={inputRef}
          type="file"
          className="hidden"
          accept=".pdf,.png,.jpg,.jpeg,.webp,application/pdf,image/png,image/jpeg,image/webp"
          onChange={handleUpload}
        />
      </div>

      {items.length === 0 ? (
        <p className="text-[11px] text-slate-500">لا توجد مرفقات مسجلة لهذا العنصر.</p>
      ) : (
        <ul className="space-y-1.5">
          {items.map((item) => (
            <li
              key={item.id}
              className="flex items-center gap-2 rounded-md border border-slate-200 bg-white px-2.5 py-1.5 text-xs"
            >
              <span className="min-w-0 flex-1 truncate font-semibold text-[#1F2937]" title={item.fileName}>
                {item.fileName}
              </span>
              <span className="text-slate-500 shrink-0">{formatSize(item.sizeBytes)}</span>
              <span className="text-slate-400 shrink-0 num-ltr" title={`SHA-256 ${item.sha256}`}>
                {item.sha256.slice(0, 8)}
              </span>
              <button
                type="button"
                disabled={busy}
                aria-label={`تنزيل ${item.fileName}`}
                onClick={() => void handleDownload(item)}
                className="p-1 rounded text-[#203A5C] hover:bg-slate-100 disabled:opacity-40"
              >
                <Download aria-hidden="true" className="w-3.5 h-3.5" />
              </button>
              <button
                type="button"
                disabled={busy}
                aria-label={`حذف ${item.fileName}`}
                onClick={() => void handleDelete(item)}
                className="p-1 rounded text-red-600 hover:bg-red-50 disabled:opacity-40"
              >
                <Trash2 aria-hidden="true" className="w-3.5 h-3.5" />
              </button>
            </li>
          ))}
        </ul>
      )}
      <p className="text-[10px] text-slate-400">
        تُخزَّن الملفات مشفّرة داخل قاعدة البيانات المحلية وتُدرج في النسخ الاحتياطي تلقائيًا — أنواع مسموحة: PDF · PNG · JPEG · WebP حتى 25 م.ب.
      </p>
    </div>
  );
}
