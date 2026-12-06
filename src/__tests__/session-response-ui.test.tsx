// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

vi.mock('../components/sections/LedgerAndReconciliationSection.js', () => ({ LedgerAndReconciliationSection: () => null }));
vi.mock('../components/NotificationBell.js', () => ({ NotificationBell: () => null }));
import { App } from '../App.js';

function snapshot(totalFiles: number): WorkspaceSnapshotDto {
  return { accounts: [], kpis: { totalFiles, openFiles: 0, totalMovements: 0 },
    officeDeposits: [], incomingLoanCheques: [], promoterBatches: [], parties: [] } as unknown as WorkspaceSnapshotDto;
}

it('does not replace a reopened workspace with a delayed old-session refresh', async () => {
  (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
  const container = document.createElement('div'); document.body.appendChild(container);
  const root = createRoot(container);
  let resolve!: (value: Response) => void;
  const delayed = new Promise<Response>(done => { resolve = done; });
  try {
    setSessionToken('SYN-OLD');
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(delayed));
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    const actualWorkspace = comptaApi.getWorkspace;
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValueOnce({ snapshot: snapshot(100) }).mockImplementation(() => actualWorkspace());
    vi.spyOn(comptaApi, 'lockDatabase').mockResolvedValue({ locked: true });
    vi.spyOn(comptaApi, 'unlockDatabase').mockResolvedValue({ token: 'SYN-NEW', snapshot: snapshot(200) });
    await act(async () => root.render(<App />));
    const refresh = Array.from(container.querySelectorAll('button')).find(button => button.textContent?.trim() === 'تحديث')!;
    await act(async () => refresh.click());
    const lock = Array.from(container.querySelectorAll('button')).find(button => button.textContent?.includes('قفل القاعدة'))!;
    await act(async () => lock.click());
    const password = container.querySelector('input[type="password"]') as HTMLInputElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(password, 'SYN-password-2026');
      password.dispatchEvent(new Event('input', { bubbles: true }));
      container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    expect(container.textContent).toContain('200');
    await act(async () => resolve(new Response(JSON.stringify({ snapshot: snapshot(777) }), { status: 200 })));
    expect(container.textContent).toContain('200');
    expect(container.textContent).not.toContain('777');
  } finally {
    await act(async () => root.unmount());
    container.remove(); setSessionToken(null); vi.restoreAllMocks(); vi.unstubAllGlobals();
  }
});
