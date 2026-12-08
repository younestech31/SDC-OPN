import React, { useRef } from 'react';
import { useDialogFocus } from './hooks/useDialogFocus.js';
import { Button } from './ui.js';

export interface UnsavedChangesDialogProps {
  /** Human-readable name of the section holding unsaved input. */
  sectionLabel: string;
  onStay: () => void;
  onDiscard: () => void;
}

/**
 * UX-04 — Warn before discarding unsaved form input on navigation/lock.
 * Options: stay (keep editing) or discard (proceed, input is lost).
 * No financial data is written to storage by this dialog.
 */
export const UnsavedChangesDialog: React.FC<UnsavedChangesDialogProps> = ({
  sectionLabel,
  onStay,
  onDiscard,
}) => {
  const dialogRef = useRef<HTMLDivElement>(null);
  useDialogFocus(dialogRef, onStay, () => true);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4" dir="rtl">
      <div
        ref={dialogRef}
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="unsaved-title"
        aria-describedby="unsaved-desc"
        tabIndex={-1}
        className="w-full max-w-md rounded-xl bg-white p-5 shadow-xl focus:outline-none"
      >
        <h2 id="unsaved-title" className="text-base font-bold text-[#1F2937]">
          تغييرات غير محفوظة
        </h2>
        <p id="unsaved-desc" className="mt-2 text-sm text-[#475569]">
          قسم «{sectionLabel}» يحتوي على مدخلات لم تُحفظ بعد. مغادرة القسم الآن ستفقد هذه
          المدخلات نهائياً. يمكنك البقاء لإكمال العمل أو تجاهل المدخلات والمتابعة.
        </p>
        <div className="mt-4 flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onStay}>
            البقاء في القسم
          </Button>
          <Button variant="danger" onClick={onDiscard}>
            تجاهل والمتابعة
          </Button>
        </div>
      </div>
    </div>
  );
};
