// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

vi.mock('../components/NotificationBell.js', () => ({ NotificationBell: () => null }));
import { App } from '../App.js';

const entry = (id: string, status: 'PendingEvidence' | 'Posted', accountCode: 'OPN' | 'SDC') => ({
  id, accountCode, status, direction: 'Receipt', occurredOn: '2026-12-07', amountCentimes: 10000,
  previousBalanceCentimes: 0, newBalanceCentimes: 10000, reference: id, evidenceReference: null, notes: null,
});
const snapshot = {
  accounts: [
    { code: 'OPN', balanceCentimes: 10000, pendingCount: 1, postedCount: 1 },
    { code: 'SDC', balanceCentimes: 20000, pendingCount: 1, postedCount: 1 },
  ],
  kpis: { totalFiles: 1, openFiles: 1, totalMovements: 4 },
  officeDeposits: [], incomingLoanCheques: [], promoterBatches: [], parties: [], statements: [],
  opnLedgerEntries: [entry('OPN-PENDING', 'PendingEvidence', 'OPN'), entry('OPN-POSTED', 'Posted', 'OPN')],
  sdcLedgerEntries: [entry('SDC-PENDING', 'PendingEvidence', 'SDC'), entry('SDC-POSTED', 'Posted', 'SDC')],
} as unknown as WorkspaceSnapshotDto;

describe('account KPI navigation', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div'); document.body.appendChild(container); root = createRoot(container);
    setSessionToken('SYN');
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValue({ snapshot });
    await act(async () => root.render(<App />));
  });
  afterEach(async () => { await act(async () => root.unmount()); container.remove(); setSessionToken(null); vi.restoreAllMocks(); });

  it('opens the correct account and filters pending entries without including the other account', async () => {
    const pending = container.querySelector('button[aria-label="عرض حركات OPN بانتظار الإثبات من أحدث 500 حركة"]') as HTMLButtonElement;
    await act(async () => pending.click());
    const headings = [...container.querySelectorAll('h3')];
    const opn = headings.find(h => h.textContent?.includes('دفتر حساب المكتب'))!.closest('[hidden]') as HTMLElement;
    const sdc = headings.find(h => h.textContent?.includes('دفتر حساب الزبائن'))!.closest('[hidden]') as HTMLElement;
    // The visible wrapper has no hidden attribute, so retrieve its parent directly.
    const opnWrapper = headings.find(h => h.textContent?.includes('دفتر حساب المكتب'))!.parentElement!.parentElement!.parentElement!.parentElement!;
    expect(document.activeElement?.tagName).toBe('SELECT');
    expect(opn).toBeNull();
    expect(sdc).not.toBeNull();
    expect(opnWrapper.textContent).toContain('OPN-PENDING');
    expect(opnWrapper.textContent).not.toContain('OPN-POSTED');
    const all = container.querySelector('button[aria-label="عرض دفتر حساب OPN"]') as HTMLButtonElement;
    await act(async () => all.click());
    expect(opnWrapper.textContent).toContain('OPN-POSTED');
    const sdcPending = container.querySelector('button[aria-label="عرض حركات SDC بانتظار الإثبات من أحدث 500 حركة"]') as HTMLButtonElement;
    await act(async () => sdcPending.click());
    expect(headings.find(h => h.textContent?.includes('دفتر حساب المكتب'))!.closest('[hidden]')).not.toBeNull();
    expect(headings.find(h => h.textContent?.includes('دفتر حساب الزبائن'))!.closest('[hidden]')).toBeNull();
    const sdcVisible = headings.find(h => h.textContent?.includes('دفتر حساب الزبائن'))!.parentElement!.parentElement!.parentElement!.parentElement!;
    expect(sdcVisible.textContent).toContain('SDC-PENDING');
    expect(sdcVisible.textContent).not.toContain('SDC-POSTED');
  });

  it('preserves an unfinished account form when switching the account filter', async () => {
    const opnHeading = [...container.querySelectorAll('h3')].find(h => h.textContent?.includes('دفتر حساب المكتب'))!;
    const panel = opnHeading.parentElement!.parentElement!.parentElement!;
    const amount = panel.querySelector('input[placeholder="1500.00"]') as HTMLInputElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(amount, '123.45');
      amount.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => (container.querySelector('button[aria-label="عرض دفتر حساب SDC"]') as HTMLButtonElement).click());
    await act(async () => (container.querySelector('button[aria-label="عرض دفتر حساب OPN"]') as HTMLButtonElement).click());
    expect(amount.value).toBe('123.45');
  });

  it('does not invent a zero balance when an account is absent', async () => {
    vi.mocked(comptaApi.getWorkspace).mockResolvedValue({ snapshot: { ...snapshot, accounts: [] } });
    const refresh = [...container.querySelectorAll('button')].find(b => b.textContent?.trim() === 'تحديث')!;
    await act(async () => refresh.click());
    expect(container.querySelector('button[aria-label="عرض دفتر حساب OPN"]')?.textContent).toContain('غير متاح');
    expect(container.textContent).toContain('الرصيد المرحّل المثبتغير متاح');
  });
});
