// @vitest-environment jsdom
import React, { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { BackupRestoreModal } from '../components/BackupRestoreModal.js';
import { comptaApi } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

class SyntheticReader {
  result: string | null = null;
  onload: (() => void) | null = null;
  readAsDataURL() { this.result = 'data:application/octet-stream;base64,U1lO'; this.onload?.(); }
}

function Host() {
  const [open, setOpen] = useState(false);
  return <><button onClick={() => setOpen(true)}>فتح نافذة الاختبار</button>{open && <BackupRestoreModal
    onClose={() => setOpen(false)} onRestored={() => {}} onRestoreUncertain={() => setOpen(false)} />}</>;
}

describe('backup dialog keyboard and focus', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    vi.stubGlobal('FileReader', SyntheticReader);
    container = document.createElement('div'); document.body.appendChild(container); root = createRoot(container);
    await act(async () => root.render(<Host />));
    const opener = container.querySelector('button')!;
    opener.focus();
    await act(async () => opener.click());
  });
  afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

  it('names the dialog and fields, traps focus, closes on Escape and restores the opener', async () => {
    const dialog = container.querySelector('[role="dialog"][aria-modal="true"]')!;
    expect(dialog.getAttribute('aria-labelledby')).toBe('backup-dialog-title');
    expect((container.querySelector('label[for="restore-backup-file"]') as HTMLLabelElement).control).toBe(container.querySelector('#restore-backup-file'));
    expect((container.querySelector('label[for="restore-backup-passphrase"]') as HTMLLabelElement).control).toBe(container.querySelector('#restore-backup-passphrase'));
    const close = dialog.querySelector('button[aria-label="إغلاق"]') as HTMLButtonElement;
    const password = dialog.querySelector('input[type="password"]') as HTMLInputElement;
    expect(document.activeElement).toBe(close);
    await act(async () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, bubbles: true, cancelable: true })));
    expect(document.activeElement).toBe(password); // disabled restore submit is skipped
    await act(async () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true })));
    expect(document.activeElement).toBe(close);
    const opener = container.querySelector('button')!;
    opener.focus();
    expect(document.activeElement).toBe(close);
    await act(async () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })));
    expect(container.querySelector('[role="dialog"]')).toBeNull();
    expect(document.activeElement).toBe(opener);
  });

  it('does not close on Escape during an in-flight restore', async () => {
    let resolve!: (result: Awaited<ReturnType<typeof comptaApi.restoreBackup>>) => void;
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockReturnValue(new Promise(done => { resolve = done; }));
    const file = container.querySelector('input[type="file"]') as HTMLInputElement;
    Object.defineProperty(file, 'files', { value: [new File(['SYN'], 'SYN.db.enc')], configurable: true });
    await act(async () => file.dispatchEvent(new Event('change', { bubbles: true })));
    const password = container.querySelector('input[type="password"]') as HTMLInputElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(password, 'SYN-passphrase-123');
      password.dispatchEvent(new Event('input', { bubbles: true }));
    });
    const form = container.querySelector('form')!;
    await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
      (container.querySelector('button[aria-label="إغلاق"]') as HTMLButtonElement).click();
    });
    expect(restore).toHaveBeenCalledTimes(1);
    await act(async () => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })));
    expect(container.querySelector('[role="dialog"]')).not.toBeNull();
    expect((container.querySelector('button[aria-label="إغلاق"]') as HTMLButtonElement).disabled).toBe(true);
    await act(async () => resolve({ token: 'SYN', restoreInfo: { preservedPreviousPath: null, sizeBytes: 1, sha256: 'SYN', restoredAtUtc: 'SYN' }, snapshot: {} as WorkspaceSnapshotDto }));
    expect(container.querySelector('[role="dialog"]')).toBeNull();
  });
});
