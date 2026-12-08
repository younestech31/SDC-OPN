import { useEffect } from 'react';

/**
 * UX-04 / form preservation — report whether a section holds unsaved input.
 *
 * Sections call this with a boolean derived from their form state (any
 * non-empty / non-default field). App uses the report to warn before
 * unmounting a section on tab switch or lock. Nothing is persisted to
 * localStorage/sessionStorage: financial input stays in memory only.
 */
export function useDirtyForm(
  isDirty: boolean,
  onDirtyChange?: (dirty: boolean) => void,
): void {
  useEffect(() => {
    onDirtyChange?.(isDirty);
  }, [isDirty, onDirtyChange]);
}

/** True when any value differs from its empty/default representation. */
export function hasUnsavedInput(values: readonly (string | number | null | undefined | boolean)[]): boolean {
  return values.some((value) => {
    if (value === null || value === undefined || value === false) return false;
    if (typeof value === 'string') return value.trim() !== '';
    if (typeof value === 'number') return value !== 0;
    return true;
  });
}
