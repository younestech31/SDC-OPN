import React, { useRef } from 'react';
import { useDialogFocus } from './hooks/useDialogFocus.js';
import { Button } from './ui.js';

export interface ConfirmDialogProps {
  title: string;
  description: React.ReactNode;
  confirmLabel: string;
  cancelLabel?: string;
  busy?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}

/**
 * Generic confirmation (replaces window.confirm for destructive /
 * seeding actions). Focus is trapped, Escape cancels, and the confirm
 * button can be disabled while busy to prevent double submission.
 */
export const ConfirmDialog: React.FC<ConfirmDialogProps> = ({
  title,
  description,
  confirmLabel,
  cancelLabel = 'إلغاء',
  busy = false,
  onConfirm,
  onCancel,
}) => {
  const dialogRef = useRef<HTMLDivElement>(null);
  useDialogFocus(dialogRef, onCancel, () => !busy);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4" dir="rtl">
      <div
        ref={dialogRef}
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="confirm-title"
        aria-describedby="confirm-desc"
        tabIndex={-1}
        className="w-full max-w-md rounded-xl bg-white p-5 shadow-xl focus:outline-none"
      >
        <h2 id="confirm-title" className="text-base font-bold text-[#1F2937]">
          {title}
        </h2>
        <div id="confirm-desc" className="mt-2 text-sm text-[#475569]">
          {description}
        </div>
        <div className="mt-4 flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            {cancelLabel}
          </Button>
          <Button variant="primary" onClick={onConfirm} disabled={busy}>
            {confirmLabel}
          </Button>
        </div>
      </div>
    </div>
  );
};
