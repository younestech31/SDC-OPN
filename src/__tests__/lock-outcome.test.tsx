// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, hasSessionToken, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

vi.mock('../components/sections/LedgerAndReconciliationSection.js', () => ({ LedgerAndReconciliationSection: () => null }));
vi.mock('../components/NotificationBell.js', () => ({ NotificationBell: () => null }));
import { App } from '../App.js';

const snapshot = {
  accounts: [], kpis: { totalFiles: 1, openFiles: 0, totalMovements: 0 },
  officeDeposits: [], incomingLoanCheques: [], promoterBatches: [], parties: [],
} as unknown as WorkspaceSnapshotDto;

describe('lock outcome', () => {
  let root: Root;
  let container: HTMLDivElement;
  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    setSessionToken('SYN-SESSION');
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValue({ snapshot });
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
    setSessionToken(null);
    vi.restoreAllMocks();
  });

  it('hides the local data but warns when the server lock was not confirmed', async () => {
    vi.spyOn(comptaApi, 'lockDatabase').mockRejectedValue(new Error('SYN-network-error'));
    await act(async () => root.render(<App />));
    const button = Array.from(container.querySelectorAll('button')).find(item => item.textContent?.includes('قفل القاعدة'))!;
    await act(async () => button.click());
    expect(hasSessionToken()).toBe(false);
    expect(container.querySelector('input[type="password"]')).not.toBeNull();
    expect(container.textContent).toContain('تعذر التأكد من قفل قاعدة البيانات على الخادم');
    expect(container.textContent).not.toContain('SYN-network-error');
  });

  it('warns when the response does not confirm the lock', async () => {
    vi.spyOn(comptaApi, 'lockDatabase').mockResolvedValue({ locked: false });
    await act(async () => root.render(<App />));
    const button = Array.from(container.querySelectorAll('button')).find(item => item.textContent?.includes('قفل القاعدة'))!;
    await act(async () => button.click());
    expect(container.textContent).toContain('تعذر التأكد من قفل قاعدة البيانات على الخادم');
    expect(hasSessionToken()).toBe(false);
  });

  it('does not send duplicate lock requests while waiting', async () => {
    let resolve!: (result: { locked: boolean }) => void;
    const lock = vi.spyOn(comptaApi, 'lockDatabase').mockReturnValue(new Promise(done => { resolve = done; }));
    await act(async () => root.render(<App />));
    const button = Array.from(container.querySelectorAll('button')).find(item => item.textContent?.includes('قفل القاعدة'))!;
    await act(async () => button.click());
    expect(button.disabled).toBe(true);
    await act(async () => button.click());
    expect(lock).toHaveBeenCalledTimes(1);
    await act(async () => resolve({ locked: true }));
    expect(container.querySelector('input[type="password"]')).not.toBeNull();
    expect(hasSessionToken()).toBe(false);
  });

  it('does not display a failure warning after a confirmed lock', async () => {
    vi.spyOn(comptaApi, 'lockDatabase').mockResolvedValue({ locked: true });
    await act(async () => root.render(<App />));
    const button = Array.from(container.querySelectorAll('button')).find(item => item.textContent?.includes('قفل القاعدة'))!;
    await act(async () => button.click());
    expect(hasSessionToken()).toBe(false);
    expect(container.querySelector('input[type="password"]')).not.toBeNull();
    expect(container.textContent).not.toContain('تعذر التأكد من قفل قاعدة البيانات على الخادم');
  });
});
