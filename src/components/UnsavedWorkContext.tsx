import React, { createContext, useContext, useEffect, useId, useMemo, useRef } from 'react';
import { hasUnsavedInput } from './hooks/useDirtyForm.js';

/**
 * UX-04 — Unsaved-input reporting.
 *
 * App wraps each tab in a provider bound to that tab. A section only has
 * to call `useReportUnsavedInput([...form values])` or
 * `useUnsavedDraft({...})`; it does not need to know which tab it belongs
 * to. Several independent forms can report at once — the provider keeps a
 * per-hook register and reports `true` when any of them is dirty.
 * Nothing is written to localStorage/sessionStorage.
 */
interface ReportApi {
  set(id: string, dirty: boolean): void;
  remove(id: string): void;
}

const ReportContext = createContext<ReportApi | null>(null);

export const UnsavedInputProvider: React.FC<{
  onDirtyChange: (dirty: boolean) => void;
  children: React.ReactNode;
}> = ({ onDirtyChange, children }) => {
  const register = useRef(new Map<string, boolean>());
  const api = useMemo<ReportApi>(() => {
    const publish = () => {
      let any = false;
      for (const value of register.current.values()) {
        if (value) { any = true; break; }
      }
      onDirtyChange(any);
    };
    return {
      set(id, dirty) {
        if (register.current.get(id) === dirty) return;
        register.current.set(id, dirty);
        publish();
      },
      remove(id) {
        if (!register.current.delete(id)) return;
        publish();
      },
    };
  }, [onDirtyChange]);

  return <ReportContext.Provider value={api}>{children}</ReportContext.Provider>;
};

/** Report `true` when the given values contain user input; `false` otherwise. */
export function useReportUnsavedInput(values: readonly unknown[]): boolean {
  const api = useContext(ReportContext);
  const id = useId();
  const dirty = hasUnsavedInput(values as readonly (string | number | boolean | null | undefined)[]);
  useEffect(() => {
    api?.set(id, dirty);
  }, [api, id, dirty]);
  useEffect(() => {
    if (!api) return;
    return () => api.remove(id);
  }, [api, id]);
  return dirty;
}

/**
 * Draft-aware variant: remembers the values present at mount and reports
 * dirty only when a field actually differs from its initial value.
 * Fields that legitimately start with a default (today's date, "0.00")
 * therefore never raise a false warning.
 */
export function useUnsavedDraft(values: Record<string, string | number | boolean | null | undefined>): boolean {
  const api = useContext(ReportContext);
  const id = useId();
  const initial = useRef<Record<string, string | number | boolean | null | undefined>>(values);
  const base = initial.current;
  const dirty = Object.keys(values).some((key) => values[key] !== base[key]);
  useEffect(() => {
    api?.set(id, dirty);
  }, [api, id, dirty]);
  useEffect(() => {
    if (!api) return;
    return () => api.remove(id);
  }, [api, id]);
  return dirty;
}
