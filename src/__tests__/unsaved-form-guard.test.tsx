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
  officeFiles: [], sdcSourceReceipts: [], auditLog: [], taxVerificationOffices: [], notifications: [],
  settlementBatches: [], attachments: [],
  opnLedgerEntries: [entry('OPN-PENDING', 'PendingEvidence', 'OPN'), entry('OPN-POSTED', 'Posted', 'OPN')],
  sdcLedgerEntries: [entry('SDC-PENDING', 'PendingEvidence', 'SDC'), entry('SDC-POSTED', 'Posted', 'SDC')],
} as unknown as WorkspaceSnapshotDto;

const tabButton = (container: HTMLElement, label: string) =>
  [...container.querySelectorAll('nav button')].find((b) => b.textContent?.includes(label)) as HTMLButtonElement;

describe('UX-04 unsaved-input guard on tab switch', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    setSessionToken('SYN');
    vi.spyOn(comptaApi, 'getAuthStatus').mockResolvedValue({ databaseExists: true, isUnlocked: true });
    vi.spyOn(comptaApi, 'getWorkspace').mockResolvedValue({ snapshot });
    await act(async () => root.render(<App />));
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
    setSessionToken(null);
    vi.restoreAllMocks();
  });

  const typeAmount = async (value: string) => {
    const heading = [...container.querySelectorAll('h3')].find((h) => h.textContent?.includes('دفتر حساب المكتب'))!;
    const panel = heading.parentElement!.parentElement!.parentElement!;
    const amount = panel.querySelector('input[placeholder="1500.00"]') as HTMLInputElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(amount, value);
      amount.dispatchEvent(new Event('input', { bubbles: true }));
    });
    return amount;
  };

  it('switches tabs silently when no form holds unsaved input', async () => {
    await act(async () => tabButton(container, 'الشيكات').click());
    expect(container.querySelector('[role="alertdialog"]')).toBeNull();
    expect(tabButton(container, 'الشيكات').getAttribute('aria-current')).toBe('page');
  });

  it('warns before an unmount would discard typed input', async () => {
    await typeAmount('123.45');
    await act(async () => tabButton(container, 'الشيكات').click());

    const dialog = container.querySelector('[role="alertdialog"]')!;
    expect(dialog).not.toBeNull();
    expect(dialog.textContent).toContain('تغييرات غير محفوظة');
    // Navigation is held back until the user decides.
    expect(tabButton(container, 'الخزينة والحسابات').getAttribute('aria-current')).toBe('page');
    const amount = [...container.querySelectorAll('input[placeholder="1500.00"]')][0] as HTMLInputElement;
    expect(amount.value).toBe('123.45');
  });

  it('staying keeps the section and its typed value', async () => {
    await typeAmount('123.45');
    await act(async () => tabButton(container, 'الشيكات').click());
    const stay = [...container.querySelectorAll('[role="alertdialog"] button')]
      .find((b) => b.textContent?.includes('البقاء')) as HTMLButtonElement;
    await act(async () => stay.click());

    expect(container.querySelector('[role="alertdialog"]')).toBeNull();
    const amount = container.querySelector('input[placeholder="1500.00"]') as HTMLInputElement;
    expect(amount.value).toBe('123.45');
    expect(tabButton(container, 'الخزينة والحسابات').getAttribute('aria-current')).toBe('page');
  });

  it('discarding proceeds to the requested tab and clears the warning', async () => {
    await typeAmount('999.00');
    await act(async () => tabButton(container, 'الشيكات').click());
    const discard = [...container.querySelectorAll('[role="alertdialog"] button')]
      .find((b) => b.textContent?.includes('تجاهل')) as HTMLButtonElement;
    await act(async () => discard.click());

    expect(container.querySelector('[role="alertdialog"]')).toBeNull();
    expect(tabButton(container, 'الشيكات').getAttribute('aria-current')).toBe('page');
  });
});
