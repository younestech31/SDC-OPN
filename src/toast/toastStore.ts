// Interactive (UI-level) toast notifications — transient feedback for user
// actions: save / delete / approve / errors. Distinct from the server-side
// operational notifications served by the header bell (rule-engine driven).
//
// The store is a tiny external store (no React dependency) so it can be
// imported from the API client and unit-tested in the plain Node environment.

export type ToastKind = 'success' | 'error' | 'warning' | 'info';

export interface ToastItem {
  id: string;
  kind: ToastKind;
  title: string;
  message?: string;
  /** milliseconds before auto-dismiss; 0 = sticky until the user closes it */
  durationMs: number;
  /** absolute timestamp (Date.now() based) when the toast expires */
  expiresAt: number;
}

export interface ToastInput {
  kind: ToastKind;
  title: string;
  message?: string;
  durationMs?: number;
}

const MAX_VISIBLE = 4;

const DEFAULT_DURATION_MS: Record<ToastKind, number> = {
  success: 4000,
  info: 4000,
  warning: 6000,
  error: 8000,
};

let items: ToastItem[] = [];
let seq = 0;
let pausedAt: number | null = null;
const listeners = new Set<() => void>();

function emit(): void {
  for (const listener of listeners) listener();
}

export function subscribeToasts(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** Snapshot identity is stable between changes so useSyncExternalStore re-renders only on change. */
export function getToastSnapshot(): ToastItem[] {
  return items;
}

export function pushToast(input: ToastInput): string {
  seq += 1;
  const id = `toast-${seq}`;
  const durationMs = input.durationMs ?? DEFAULT_DURATION_MS[input.kind];
  const item: ToastItem = {
    id,
    kind: input.kind,
    title: input.title,
    message: input.message,
    durationMs,
    expiresAt: durationMs > 0 ? Date.now() + durationMs : Number.POSITIVE_INFINITY,
  };
  // Keep only the newest MAX_VISIBLE — oldest entries drop off the stack.
  items = [...items, item].slice(-MAX_VISIBLE);
  emit();
  return id;
}

export function dismissToast(id: string): void {
  const next = items.filter((item) => item.id !== id);
  if (next.length !== items.length) {
    items = next;
    emit();
  }
}

export function clearToasts(): void {
  if (items.length > 0) {
    items = [];
    emit();
  }
}

/** Pause auto-dismiss while the user hovers/focuses the stack (shifts expiry on resume). */
export function setToastsPaused(paused: boolean): void {
  if (paused && pausedAt === null) {
    pausedAt = Date.now();
    return;
  }
  if (!paused && pausedAt !== null) {
    const shift = Date.now() - pausedAt;
    pausedAt = null;
    items = items.map((item) =>
      item.expiresAt === Number.POSITIVE_INFINITY ? item : { ...item, expiresAt: item.expiresAt + shift }
    );
    emit();
  }
}

/** Dismiss expired toasts; no-op while paused. Called on an interval by ToastHost. */
export function sweepToasts(now: number = Date.now()): void {
  if (pausedAt !== null) return;
  const alive = items.filter((item) => item.expiresAt > now);
  if (alive.length !== items.length) {
    items = alive;
    emit();
  }
}

/** Programmatic API used by the API client and by components for button-level feedback. */
export const toast = {
  success: (title: string, message?: string): string => pushToast({ kind: 'success', title, message }),
  error: (title: string, message?: string): string => pushToast({ kind: 'error', title, message }),
  warning: (title: string, message?: string): string => pushToast({ kind: 'warning', title, message }),
  info: (title: string, message?: string): string => pushToast({ kind: 'info', title, message }),
  dismiss: dismissToast,
  clear: clearToasts,
};
