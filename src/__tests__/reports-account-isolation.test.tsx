// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

vi.mock('../components/sections/LedgerAndReconciliationSection.js', () => ({
  LedgerAndReconciliationSection: () => null,
}));

import { ReportsSection } from '../components/sections/ReportsSection.js';

const ledgerEntry = (id: string, accountCode: 'OPN' | 'SDC', reference: string) => ({
  id,
  accountCode,
  status: 'Posted',
  direction: 'Receipt',
  occurredOn: '2026-12-05',
  amountCentimes: 12500,
  previousBalanceCentimes: 0,
  newBalanceCentimes: 12500,
  paymentMethod: 'Transfer',
  reference,
  evidenceReference: `SYN-PROOF-${accountCode}`,
  notes: null,
});

const snapshot = {
  accounts: [
    { code: 'OPN', balanceCentimes: 12500, pendingCount: 0, postedCount: 1 },
    { code: 'SDC', balanceCentimes: 25000, pendingCount: 0, postedCount: 1 },
  ],
  officeProfile: {
    officeName: 'SYNTHETIC NOTARY OFFICE',
    notaryName: 'SYNTHETIC NOTARY',
    wilaya: 'SYNTHETIC',
    taxId: 'SYN-TAX-ID',
    address: 'SYNTHETIC ADDRESS',
  },
  opnLedgerEntries: [
    ledgerEntry('SYN-OPN-ENTRY', 'OPN', 'SYN-OPN-ONLY-REFERENCE'),
  ],
  sdcLedgerEntries: [
    ledgerEntry('SYN-SDC-ENTRY', 'SDC', 'SYN-SDC-ONLY-REFERENCE'),
  ],
  officeDeposits: [],
  incomingLoanCheques: [],
  promoterBatches: [],
  parties: [],
  officeFiles: [],
  sdcClientEntries: [],
} as unknown as WorkspaceSnapshotDto;

describe('treasury statement report account isolation', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;

  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
  });

  const openReport = async (label: string) => {
    const button = [...container.querySelectorAll('button')]
      .find(item => item.textContent?.includes(label));
    expect(button).toBeTruthy();
    await act(async () => (button as HTMLButtonElement).click());
  };

  it('prints only OPN ledger rows in the OPN statement and only SDC rows in the SDC statement', async () => {
    await act(async () => root.render(
      <ReportsSection snapshot={snapshot} onUpdated={vi.fn()} onError={vi.fn()} />,
    ));

    await openReport('كشف حساب الخزينة OPN');
    expect(container.textContent).toContain('SYN-OPN-ONLY-REFERENCE');
    expect(container.textContent).not.toContain('SYN-SDC-ONLY-REFERENCE');
    expect(container.textContent).toContain('SYN-PROOF-OPN');
    expect(container.textContent).not.toContain('SYN-PROOF-SDC');

    const close = [...container.querySelectorAll('button')]
      .find(item => item.textContent?.includes('إغلاق'));
    await act(async () => (close as HTMLButtonElement).click());
    await openReport('كشف حساب الخزينة SDC');

    expect(container.textContent).toContain('SYN-SDC-ONLY-REFERENCE');
    expect(container.textContent).not.toContain('SYN-OPN-ONLY-REFERENCE');
    expect(container.textContent).toContain('SYN-PROOF-SDC');
    expect(container.textContent).not.toContain('SYN-PROOF-OPN');
  });
});
