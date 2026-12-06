import React from 'react';

/** SEC-05d: guidance only; size limits and restore transport remain unresolved. */
export const BackupSizeWarning: React.FC = () => (
  <p className="rounded-lg border border-amber-300 bg-amber-50 px-3 py-2 text-xs text-amber-950">
    قد تتعذر استعادة النسخ الكبيرة عبر الواجهة حتى إذا لم يتجاوز الملف 64 ميبيبايت، بسبب حد حجم الطلب.
    نجاح التصدير وحده لا يثبت إمكانية الاستعادة؛ يلزم اختبارها على نسخة اصطناعية وجهاز آمن قبل الاعتماد.
  </p>
);
