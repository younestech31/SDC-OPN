// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, hasSessionToken, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import { PassphraseModal } from '../components/PassphraseModal.js';

vi.mock('../components/sections/LedgerAndReconciliationSection.js', () => ({ LedgerAndReconciliationSection: () => null }));
vi.mock('../components/NotificationBell.js', () => ({ NotificationBell: () => null }));
import { App } from '../App.js';

class SyntheticReader {
  result: string | null = null;
  onload: (() => void) | null = null;
  readAsDataURL() { this.result = 'data:application/octet-stream;base64,U1lO'; this.onload?.(); }
}
const snapshot = {
  accounts: [], kpis: { totalFiles: 1, openFiles: 0, totalMovements: 0 },
  officeDeposits: [], incomingLoanCheques: [], promoterBatches: [], parties: [],
} as unknown as WorkspaceSnapshotDto;

async function chooseAndSubmit(container: HTMLElement, confirm: boolean) {
  const file = container.querySelector('input[type="file"]') as HTMLInputElement;
  Object.defineProperty(file, 'files', { value: [new File(['SYN'], 'SYN-restore.db')], configurable: true });
  await act(async () => file.dispatchEvent(new Event('change', { bubbles: true })));
  const password = container.querySelector('input[type="password"]') as HTMLInputElement;
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(password, 'SYN-password-2026');
    password.dispatchEvent(new Event('input', { bubbles: true }));
  });
  const form = container.querySelector('form')!;
  const submit = () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  if (confirm) await act(async () => { submit(); });
  await act(async () => { submit(); });
}

describe('uncertain restore outcome', () => {
  let root: Root;
  let container: HTMLDivElement;
  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    vi.stubGlobal('FileReader', SyntheticReader);
    container = document.createElement('div'); document.body.appendChild(container);
    root = createRoot(container);
    setSessionToken('SYN-OLD-SESSION');
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove(); setSessionToken(null); vi.restoreAllMocks(); vi.unstubAllGlobals();
  });

  it('hides old workspace and clears token after an unconfirmed restore from the open screen', async () => {
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValue({ snapshot });
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockRejectedValue(new Error('SYN response lost'));
    await act(async () => root.render(<App />));
    const open = Array.from(container.querySelectorAll('button')).find(button => button.textContent?.includes('النسخ الاحتياطي والاستعادة'))!;
    await act(async () => open.click());
    await chooseAndSubmit(container, true);
    expect(restore).toHaveBeenCalledTimes(1);
    expect(hasSessionToken()).toBe(false);
    expect(container.textContent).toContain('قد تكون الاستعادة قد اكتملت');
    expect(container.textContent).toContain('لا يمكن تأكيد قفل الخادم');
    expect(container.textContent).not.toContain('تأكيد تنفيذ الاستعادة');
    expect(container.textContent).not.toContain('الخزينة والحسابات');
    expect(container.querySelector('input[type="password"]')).not.toBeNull();
  });

  it('does not clear the session for local validation before a request is sent', async () => {
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValue({ snapshot });
    const restore = vi.spyOn(comptaApi, 'restoreBackup');
    await act(async () => root.render(<App />));
    const open = Array.from(container.querySelectorAll('button')).find(button => button.textContent?.includes('النسخ الاحتياطي والاستعادة'))!;
    await act(async () => open.click());
    const file = container.querySelector('input[type="file"]') as HTMLInputElement;
    Object.defineProperty(file, 'files', { value: [new File(['SYN'], 'SYN-local.db')], configurable: true });
    await act(async () => file.dispatchEvent(new Event('change', { bubbles: true })));
    const form = container.querySelector('form')!;
    await act(async () => { form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
    expect(restore).not.toHaveBeenCalled();
    expect(hasSessionToken()).toBe(true);
    expect(container.textContent).toContain('يجب إدخال عبارة المرور');
    expect(container.textContent).toContain('الخزينة والحسابات');
  });

  it('does not offer database creation based on stale absence after an uncertain restore', async () => {
    vi.spyOn(comptaApi, 'restoreBackup').mockRejectedValue(new Error('SYN response lost'));
    const create = vi.spyOn(comptaApi, 'initDatabase');
    await act(async () => root.render(<PassphraseModal databaseExists={false} onUnlocked={vi.fn()} />));
    await chooseAndSubmit(container, false);
    expect(container.textContent).toContain('قد تكون الاستعادة قد اكتملت');
    expect(container.textContent).toContain('فتح القاعدة');
    expect(container.textContent).not.toContain('إنشاء وفتح القاعدة');
    expect(create).not.toHaveBeenCalled();
  });

  it('warns and returns to reopening rather than retaining a ready-to-retry restore on the locked screen', async () => {
    const restore = vi.spyOn(comptaApi, 'restoreBackup').mockRejectedValue(new Error('SYN response lost'));
    await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
    await chooseAndSubmit(container, false);
    expect(restore).toHaveBeenCalledTimes(1);
    expect(hasSessionToken()).toBe(false);
    expect(container.textContent).toContain('قد تكون الاستعادة قد اكتملت');
    expect(container.textContent).toContain('لا يمكن تأكيد قفل الخادم');
    expect(container.textContent).not.toContain('SYN-restore.db');
    expect(container.textContent).not.toContain('تأكيد الاستعادة');
  });
});
