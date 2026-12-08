// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { DepositsAndPromoterSection } from '../components/sections/DepositsAndPromoterSection.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

const snapshot = {
  parties: [], officeDeposits: [], sdcSourceReceipts: [], opnLedgerEntries: [], sdcLedgerEntries: [],
  promoterBatches: [
    { id: 'b1', status: 'Draft', promoterName: 'SYN A', totalAmountCentimes: 10000, periodStart: '2026-01-01', periodEnd: '2026-02-01', cheque: null,
      lines: [{ id: 'l1', lineKind: 'Allocation', clientName: 'SYN client', officeFileReference: 'SYN file', sourceReference: 'SYN source',
        availableAtDraftCentimes: 10000, proposedAmountCentimes: 8000, decision: 'Included', reviewReason: 'SYN reason' }] },
    { id: 'b2', status: 'Draft', promoterName: 'SYN B', totalAmountCentimes: 0, periodStart: '2026-01-01', periodEnd: '2026-02-01', cheque: null, lines: [] },
  ],
} as unknown as WorkspaceSnapshotDto;

describe('promoter batch line selection', () => {
  let container: HTMLDivElement; let root: ReturnType<typeof createRoot>;
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div'); document.body.appendChild(container); root = createRoot(container);
    await act(async () => root.render(<DepositsAndPromoterSection snapshot={snapshot} mode="promoter" onUpdated={vi.fn()} onError={vi.fn()} />));
  });
  afterEach(async () => { await act(async () => root.unmount()); container.remove(); });
  it('provides a focusable labelled selection button with pressed state and populated review', async () => {
    const button = container.querySelector('button[aria-label="اختيار سطر تخصيص زبون — SYN client — SYN file"]') as HTMLButtonElement;
    expect(button).not.toBeNull(); expect(button.getAttribute('aria-pressed')).toBe('false');
    button.focus(); expect(document.activeElement).toBe(button);
    await act(async () => button.click());
    expect(button.getAttribute('aria-pressed')).toBe('true');
    const form = [...container.querySelectorAll('form')].find(f => f.textContent?.includes('مراجعة السطر المحدد'))!;
    expect(form).toBeDefined();
    expect((form.querySelector('input[inputmode="decimal"]') as HTMLInputElement).value).toBe('80.00');
    expect((form.querySelector('input[placeholder^="السبب"]') as HTMLInputElement).value).toBe('SYN reason');
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('SYN B'))!.click());
    expect(container.textContent).not.toContain('مراجعة السطر المحدد');
  });
});
