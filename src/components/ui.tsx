import React, { useId } from 'react';

/**
 * UX-03 — Shared UI primitives (no new dependency).
 *
 * Pilot scope: Button, Card, FormField, StatusBadge, EmptyState,
 * LoadingState, Alert. Sections migrate incrementally; existing
 * ad-hoc markup keeps working until migrated.
 *
 * Design tokens match src/index.css (--brand-navy #203A5C, --brand-gold
 * #B68A4B, border #E2E8F0). All interactive elements keep a visible
 * focus ring and an accessible name; status is never conveyed by
 * color alone.
 */

// ---------------------------------------------------------------- Button

export type ButtonVariant = 'primary' | 'secondary' | 'gold' | 'danger' | 'ghost';
export type ButtonSize = 'sm' | 'md';

const BUTTON_VARIANTS: Record<ButtonVariant, string> = {
  primary: 'bg-[#203A5C] hover:bg-[#172B45] text-white border border-transparent',
  secondary: 'bg-white hover:bg-slate-50 text-[#1F2937] border border-[#CBD5E1]',
  gold: 'bg-[#B68A4B] hover:bg-[#9E753C] text-white border border-transparent',
  danger: 'bg-white hover:bg-red-50 text-red-800 border border-red-300',
  ghost: 'bg-transparent hover:bg-slate-100 text-[#475569] border border-transparent',
};

const BUTTON_SIZES: Record<ButtonSize, string> = {
  sm: 'h-8 px-3 text-xs',
  md: 'h-9 px-4 text-xs',
};

export interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: ButtonVariant;
  size?: ButtonSize;
}

export const Button: React.FC<ButtonProps> = ({
  variant = 'primary',
  size = 'md',
  type = 'button',
  className = '',
  ...rest
}) => (
  <button
    type={type}
    className={`inline-flex items-center justify-center gap-1.5 rounded-lg font-semibold whitespace-nowrap shrink-0 transition-colors disabled:opacity-40 disabled:cursor-not-allowed focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C] ${BUTTON_VARIANTS[variant]} ${BUTTON_SIZES[size]} ${className}`.trim()}
    {...rest}
  />
);

// ------------------------------------------------------------------ Card

export const Card: React.FC<{ className?: string; children: React.ReactNode }> = ({
  className = '',
  children,
}) => (
  <div className={`bg-white border border-[#E2E8F0] rounded-xl p-5 ${className}`.trim()}>
    {children}
  </div>
);

// ------------------------------------------------------------- FormField

export interface FormFieldProps {
  label: string;
  /** Explicit control id. When omitted a stable id is generated. */
  htmlFor?: string;
  hint?: string;
  error?: string | null;
  required?: boolean;
  className?: string;
  /** Single input/select/textarea element; id + aria wiring is injected. */
  children: React.ReactElement;
}

export const FormField: React.FC<FormFieldProps> = ({
  label,
  htmlFor,
  hint,
  error,
  required = false,
  className = '',
  children,
}) => {
  const autoId = useId();
  const controlId = htmlFor ?? `ff-${autoId.replace(/[^a-zA-Z0-9_-]/g, '')}`;
  const hintId = hint ? `${controlId}-hint` : undefined;
  const errorId = error ? `${controlId}-error` : undefined;
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined;

  const control = React.cloneElement(children as React.ReactElement<Record<string, unknown>>, {
    id: (children.props as { id?: string }).id ?? controlId,
    'aria-describedby': describedBy,
    'aria-invalid': error ? true : undefined,
    'aria-required': required ? true : undefined,
  });

  return (
    <div className={className}>
      <label htmlFor={controlId} className="block text-xs font-semibold text-[#475569] mb-1">
        {label}
        {required ? <span aria-hidden="true" className="text-red-700"> *</span> : null}
      </label>
      {control}
      {hint && !error ? (
        <p id={hintId} className="mt-1 text-[11px] text-[#64748B]">
          {hint}
        </p>
      ) : null}
      {error ? (
        <p id={errorId} role="alert" className="mt-1 text-[11px] font-medium text-red-800">
          {error}
        </p>
      ) : null}
    </div>
  );
};

// ----------------------------------------------------------- StatusBadge

export type StatusTone = 'slate' | 'amber' | 'emerald' | 'red' | 'sky';

const TONE_CLASSES: Record<StatusTone, string> = {
  slate: 'bg-slate-100 text-[#475569] border-[#E2E8F0]',
  amber: 'bg-amber-50 text-amber-900 border-amber-200',
  emerald: 'bg-emerald-50 text-emerald-900 border-emerald-200',
  red: 'bg-red-50 text-red-900 border-red-200',
  sky: 'bg-sky-50 text-sky-900 border-sky-200',
};

export interface StatusBadgeProps {
  status: string;
  labels: Readonly<Record<string, string>>;
  tone?: StatusTone;
  className?: string;
}

/**
 * Status is shown as text (never color alone). Unknown statuses are
 * surfaced explicitly instead of being silently mapped to a known label.
 */
export const StatusBadge: React.FC<StatusBadgeProps> = ({
  status,
  labels,
  tone = 'slate',
  className = '',
}) => {
  const known = Object.hasOwn(labels, status);
  const text = known ? labels[status] : `حالة غير معروفة: ${status}`;
  const effectiveTone: StatusTone = known ? tone : 'amber';
  return (
    <span
      className={`inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-[11px] font-semibold whitespace-nowrap ${TONE_CLASSES[effectiveTone]} ${className}`.trim()}
    >
      <span aria-hidden="true" className="w-1.5 h-1.5 rounded-full bg-current opacity-70" />
      {text}
    </span>
  );
};

// ------------------------------------------------------------ EmptyState

export interface EmptyStateProps {
  title: string;
  description?: string;
  action?: React.ReactNode;
  className?: string;
}

export const EmptyState: React.FC<EmptyStateProps> = ({
  title,
  description,
  action,
  className = '',
}) => (
  <div
    className={`flex flex-col items-center justify-center gap-1.5 rounded-lg border border-dashed border-[#CBD5E1] bg-slate-50 px-4 py-8 text-center ${className}`.trim()}
  >
    <p className="text-sm font-bold text-[#1F2937]">{title}</p>
    {description ? <p className="max-w-md text-xs text-[#64748B]">{description}</p> : null}
    {action ? <div className="mt-2">{action}</div> : null}
  </div>
);

// ----------------------------------------------------------- LoadingState

export const LoadingState: React.FC<{ message?: string; className?: string }> = ({
  message = 'جاري التحميل...',
  className = '',
}) => (
  <div
    role="status"
    aria-live="polite"
    className={`flex items-center justify-center gap-2 rounded-lg border border-[#E2E8F0] bg-white px-4 py-6 text-xs text-[#64748B] ${className}`.trim()}
  >
    <span
      aria-hidden="true"
      className="h-3.5 w-3.5 animate-spin rounded-full border-2 border-[#CBD5E1] border-t-[#203A5C]"
    />
    <span>{message}</span>
  </div>
);

// ----------------------------------------------------------------- Alert

export type AlertVariant = 'info' | 'warning' | 'error' | 'success';

const ALERT_CLASSES: Record<AlertVariant, string> = {
  info: 'border-sky-200 bg-sky-50 text-sky-950',
  warning: 'border-amber-200 bg-amber-50 text-amber-950',
  error: 'border-red-300 bg-red-50 text-red-950',
  success: 'border-emerald-200 bg-emerald-50 text-emerald-950',
};

export interface AlertProps {
  variant?: AlertVariant;
  title?: string;
  children: React.ReactNode;
  onDismiss?: () => void;
  dismissLabel?: string;
  className?: string;
}

export const Alert: React.FC<AlertProps> = ({
  variant = 'info',
  title,
  children,
  onDismiss,
  dismissLabel = 'إخفاء',
  className = '',
}) => (
  <div
    role={variant === 'error' || variant === 'warning' ? 'alert' : 'status'}
    className={`rounded-lg border px-4 py-2.5 text-xs ${ALERT_CLASSES[variant]} ${className}`.trim()}
  >
    <div className="flex items-start justify-between gap-2">
      <div className="space-y-0.5">
        {title ? <p className="font-bold">{title}</p> : null}
        <div>{children}</div>
      </div>
      {onDismiss ? (
        <button
          type="button"
          onClick={onDismiss}
          className="shrink-0 underline rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]"
        >
          {dismissLabel}
        </button>
      ) : null}
    </div>
  </div>
);
