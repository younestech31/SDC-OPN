// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import { BackupRestoreModal } from '../components/BackupRestoreModal.js';
import { PassphraseModal } from '../components/PassphraseModal.js';

class ControlledFileReader {
  static pending: ControlledFileReader[] = [];
  result: string | null = null;
  onload: (() => void) | null = null;
  onerror: (() => void) | null = null;
  onabort: (() => void) | null = null;
  readAsDataURL() { ControlledFileReader.pending.push(this); }
  succeed(base64: string) { this.result = `data:application/octet-stream;base64,${base64}`; this.onload?.(); }
  fail() { this.onerror?.(); }
}

async function selectFile(container: HTMLElement, name: string) {
  const input = container.querySelector('input[type="file"]') as HTMLInputElement;
  Object.defineProperty(input, 'files', { value: [new File(['SYN'], name)], configurable: true });
  await act(async () => input.dispatchEvent(new Event('change', { bubbles: true })));
  return ControlledFileReader.pending.at(-1)!;
}

async function enterPassphrase(container: HTMLElement) {
  const input = container.querySelector('input[type="password"]') as HTMLInputElement;
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, 'SYN-passphrase-123');
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
}

async function submit(container: HTMLElement) {
  const form = container.querySelector('form')!;
  await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
}

describe('restore file selection races', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    ControlledFileReader.pending = [];
    vi.stubGlobal('FileReader', ControlledFileReader);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    setSessionToken(null);
  });

  it('blocks restoring a previous file while the new selection is still reading', async () => {
    await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    await act(async () => first.succeed('QQ=='));
    await enterPassphrase(container);
    await submit(container);
    expect(container.textContent).toContain('SYN-A.db');

    await selectFile(container, 'SYN-B.db');
    const restore = vi.spyOn(comptaApi, 'restoreBackup');
    await submit(container); // even a programmatic submit must not use A
    expect(restore).not.toHaveBeenCalled();
    const restoreButton = container.querySelector('form button[type="submit"]') as HTMLButtonElement;
    expect(restoreButton.disabled).toBe(true);
    expect(container.textContent).not.toContain('تأكيد نهائي');
  });

  it('keeps the newest file when an earlier read completes or fails late', async () => {
    await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    const second = await selectFile(container, 'SYN-B.db');
    await act(async () => second.succeed('Qg=='));
    await act(async () => first.succeed('QQ=='));
    await act(async () => first.fail());
    await enterPassphrase(container);
    await submit(container);
    expect(container.textContent).toContain('SYN-B.db');
    expect(container.textContent).not.toContain('SYN-A.db');
  });

  it('sends only the most recently selected bytes after confirmation', async () => {
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockResolvedValue({
      token: 'SYN-TOKEN', restoreInfo: { preservedPreviousPath: null, sizeBytes: 1, sha256: 'SYN', restoredAtUtc: 'SYN' },
      snapshot: {} as WorkspaceSnapshotDto,
    });
    await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    const second = await selectFile(container, 'SYN-B.db');
    await act(async () => second.succeed('Qg=='));
    await act(async () => first.succeed('QQ=='));
    await enterPassphrase(container);
    await submit(container);
    await submit(container);
    expect(restore).toHaveBeenCalledTimes(1);
    expect(restore).toHaveBeenCalledWith('SYN-passphrase-123', 'Qg==');
  });

  it('fails closed when the selected file cannot be read', async () => {
    await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    await act(async () => first.succeed('QQ=='));
    const second = await selectFile(container, 'SYN-B.db');
    await act(async () => second.fail());
    expect(container.textContent).toContain('تعذرت قراءة ملف النسخة');
    expect((container.querySelector('form button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it.each(['open', 'locked'] as const)('rejects an oversized %s restore before reading and invalidates prior reads', async mode => {
    await act(async () => root.render(mode === 'open'
      ? <BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />
      : <PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const previous = await selectFile(container, 'SYN-A.db');
    const input = container.querySelector('input[type="file"]') as HTMLInputElement;
    const oversized = new File(['SYN'], 'SYN-large.db');
    Object.defineProperty(oversized, 'size', { value: 64 * 1024 * 1024 + 1 });
    Object.defineProperty(input, 'files', { value: [oversized], configurable: true });
    await act(async () => input.dispatchEvent(new Event('change', { bubbles: true })));
    expect(ControlledFileReader.pending).toHaveLength(1);
    await act(async () => previous.succeed('QQ=='));
    expect(container.textContent).toContain('يتجاوز الحد المسموح به');
    expect((container.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);
    const restore = vi.spyOn(comptaApi, 'restoreBackup');
    await submit(container);
    expect(restore).not.toHaveBeenCalled();
  });

  it.each(['open', 'locked'] as const)('accepts a file exactly at the %s client size limit for reading', async mode => {
    await act(async () => root.render(mode === 'open'
      ? <BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />
      : <PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const input = container.querySelector('input[type="file"]') as HTMLInputElement;
    const file = new File(['SYN'], 'SYN-boundary.db');
    Object.defineProperty(file, 'size', { value: 64 * 1024 * 1024 });
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    await act(async () => input.dispatchEvent(new Event('change', { bubbles: true })));
    expect(ControlledFileReader.pending).toHaveLength(1);
  });

  it('keeps the latest selection on the locked screen', async () => {
    await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    const second = await selectFile(container, 'SYN-B.db');
    await act(async () => second.succeed('Qg=='));
    await act(async () => first.succeed('QQ=='));
    expect(container.textContent).toContain('SYN-B.db');
    expect(container.textContent).not.toContain('SYN-A.db');
  });

  it('locked screen blocks pending reads and sends only the newest file', async () => {
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockResolvedValue({
      token: 'SYN-TOKEN', restoreInfo: { preservedPreviousPath: null, sizeBytes: 1, sha256: 'SYN', restoredAtUtc: 'SYN' },
      snapshot: {} as WorkspaceSnapshotDto,
    });
    await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    await act(async () => first.succeed('QQ=='));
    const second = await selectFile(container, 'SYN-B.db');
    await enterPassphrase(container);
    await submit(container);
    expect(restore).not.toHaveBeenCalled();
    expect((container.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);
    await act(async () => second.succeed('Qg=='));
    await submit(container);
    expect(restore).toHaveBeenCalledWith('SYN-passphrase-123', 'Qg==');
  });

  it('locked screen reports a failed read and leaves restore disabled', async () => {
    await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const reader = await selectFile(container, 'SYN-failed.db');
    await act(async () => reader.fail());
    expect(container.textContent).toContain('تعذرت قراءة ملف النسخة');
    expect((container.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it.each(['open', 'locked'] as const)('does not submit duplicate %s restores in the same event turn', async mode => {
    type RestoreResult = Awaited<ReturnType<typeof comptaApi.restoreBackup>>;
    let resolve!: (result: RestoreResult) => void;
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockReturnValue(new Promise<RestoreResult>(done => { resolve = done; }));
    await act(async () => root.render(mode === 'open'
      ? <BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />
      : <PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const reader = await selectFile(container, 'SYN.db');
    await act(async () => reader.succeed('U1lO'));
    await enterPassphrase(container);
    if (mode === 'open') await submit(container);
    const form = container.querySelector('form')!;
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    expect(restore).toHaveBeenCalledTimes(1);
    await act(async () => resolve({
      token: 'SYN-TOKEN', restoreInfo: { preservedPreviousPath: null, sizeBytes: 1, sha256: 'SYN', restoredAtUtc: 'SYN' },
      snapshot: {} as WorkspaceSnapshotDto,
    }));
  });

  it.each(['open', 'locked'] as const)('prevents file changes and cancellation during %s restore submission', async mode => {
    type RestoreResult = Awaited<ReturnType<typeof comptaApi.restoreBackup>>;
    let resolve!: (result: RestoreResult) => void;
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockReturnValue(new Promise<RestoreResult>(done => { resolve = done; }));
    const close = vi.fn();
    await act(async () => root.render(mode === 'open'
      ? <BackupRestoreModal onClose={close} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />
      : <PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const reader = await selectFile(container, 'SYN-B.db');
    await act(async () => reader.succeed('Qg=='));
    await enterPassphrase(container);
    if (mode === 'open') await submit(container); // explicit confirmation
    await submit(container);
    await submit(container); // no duplicate request while pending
    expect(restore).toHaveBeenCalledTimes(1);
    expect((container.querySelector('input[type="file"]') as HTMLInputElement).disabled).toBe(true);
    const cancel = mode === 'open'
      ? container.querySelector('button[aria-label="إغلاق"]') as HTMLButtonElement
      : Array.from(container.querySelectorAll('button')).find(button => button.textContent === 'رجوع')!;
    expect(cancel.disabled).toBe(true);
    await act(async () => cancel.click());
    expect(close).not.toHaveBeenCalled();
    await act(async () => resolve({
      token: 'SYN-TOKEN', restoreInfo: { preservedPreviousPath: null, sizeBytes: 1, sha256: 'SYN', restoredAtUtc: 'SYN' },
      snapshot: {} as WorkspaceSnapshotDto,
    }));
  });

  it('does not revive restore mode when a cancelled file read finishes', async () => {
    await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    const first = await selectFile(container, 'SYN-A.db');
    await act(async () => first.succeed('QQ=='));
    const second = await selectFile(container, 'SYN-B.db');
    const back = Array.from(container.querySelectorAll('button')).find(button => button.textContent === 'رجوع')!;
    await act(async () => back.click());
    await act(async () => second.succeed('Qg=='));
    expect(container.textContent).not.toContain('SYN-B.db');
    expect(container.textContent).not.toContain('تأكيد الاستعادة');
  });
});
