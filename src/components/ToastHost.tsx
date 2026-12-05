import React, { useEffect, useSyncExternalStore } from 'react';
import { AlertTriangle, CheckCircle2, Info, X, XCircle } from 'lucide-react';
import {
  dismissToast,
  getToastSnapshot,
  setToastsPaused,
  subscribeToasts,
  sweepToasts,
  type ToastKind,
} from '../toast/toastStore.js';

const KIND_STYLE: Record<
  ToastKind,
  { icon: typeof CheckCircle2; iconClass: string; accentClass: string }
> = {
  success: { icon: CheckCircle2, iconClass: 'text-emerald-600', accentClass: 'border-emerald-500' },
  error: { icon: XCircle, iconClass: 'text-red-600', accentClass: 'border-red-500' },
  warning: { icon: AlertTriangle, iconClass: 'text-amber-500', accentClass: 'border-amber-500' },
  info: { icon: Info, iconClass: 'text-sky-600', accentClass: 'border-sky-500' },
};

const KIND_LABEL: Record<ToastKind, string> = {
  success: 'نجاح',
  error: 'خطأ',
  warning: 'تحذير',
  info: 'معلومة',
};

/**
 * Global toast stack: fixed, top-centered (RTL-safe), max 4 items.
 * Hovering the stack pauses auto-dismiss so users can read/copy errors.
 */
export function ToastHost() {
  const toasts = useSyncExternalStore(subscribeToasts, getToastSnapshot, getToastSnapshot);

  useEffect(() => {
    const timer = window.setInterval(() => sweepToasts(), 250);
    return () => window.clearInterval(timer);
  }, []);

  if (toasts.length === 0) {
    return null;
  }

  return (
    <div
      className="pointer-events-none fixed inset-x-0 top-3 z-[100] flex justify-center"
      dir="rtl"
      onMouseEnter={() => setToastsPaused(true)}
      onMouseLeave={() => setToastsPaused(false)}
      onFocus={() => setToastsPaused(true)}
      onBlur={() => setToastsPaused(false)}
      aria-live="polite"
    >
      <div className="flex w-full max-w-md flex-col gap-2 px-4">
        {toasts.map((item) => {
          const style = KIND_STYLE[item.kind];
          const Icon = style.icon;
          return (
            <div
              key={item.id}
              role={item.kind === 'error' ? 'alert' : 'status'}
              className={`pointer-events-auto animate-[toast-in_0.22s_ease-out] rounded-lg border border-slate-200 border-s-4 ${style.accentClass} bg-white px-4 py-3 shadow-xl shadow-slate-900/10`}
            >
              <div className="flex items-start gap-3">
                <Icon aria-hidden="true" className={`mt-0.5 size-5 shrink-0 ${style.iconClass}`} />
                <div className="min-w-0 flex-1">
                  <p className="text-sm font-bold text-slate-800">
                    <span className="sr-only">{KIND_LABEL[item.kind]}: </span>
                    {item.title}
                  </p>
                  {item.message ? (
                    <p className="mt-0.5 text-xs leading-5 text-slate-500">{item.message}</p>
                  ) : null}
                </div>
                <button
                  type="button"
                  aria-label="إغلاق التنبيه"
                  onClick={() => dismissToast(item.id)}
                  className="rounded p-1 text-slate-400 transition-colors hover:bg-slate-100 hover:text-slate-600"
                >
                  <X aria-hidden="true" className="size-3.5" />
                </button>
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}
