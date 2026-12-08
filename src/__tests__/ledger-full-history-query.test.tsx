// @vitest-environment jsdom
// FIN-R05: the workspace snapshot only carries the latest 500 entries per
// account, while the pending counter covers the whole account. "Full history"
// must therefore hit the server query (all pages) instead of silently filtering
// the visible window, and filtered pages must not fake a zero running balance.
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { LedgerAndReconciliationSection } from '../components/sections/LedgerAndReconciliationSection.js';
import type { LedgerEntryDto, LedgerEntryPageDto, WorkspaceSnapshotDto } from '../types/compta.js';

const entry = (id: string, overrides: Partial<LedgerEntryDto> = {}): LedgerEntryDto => ({
  id,
  treasuryAccountId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
  accountCode: 'OPN',
  direction: 'Receipt',
  amountCentimes: 10000,
  occurredOn: '2026-12-07',
  recordedAtUtcUnixMs: 1_766_000_000_000,
  status: 'Posted',
  reference: id,
  evidenceReference: 'SYN-EVIDENCE',
  notes: null,
  postedAtUtcUnixMs: 1_766_000_100_000,
  paymentMethod: 'Cash',
  previousBalanceCentimes: 0,
  newBalanceCentimes: 10000,
  ...overrides,
});

const snapshot = {
  kpis: { totalFiles: 0, openFiles: 0, totalMovements: 0 },
  accounts: [
    { code: 'OPN', balanceCentimes: 10000, pendingCount: 620, postedCount: 12 },
    { code: 'SDC', balanceCentimes: 0, pendingCount: 0, postedCount: 0 },
  ],
  opnLedgerEntries: [entry('SYN-INSIDE-WINDOW')],
  sdcLedgerEntries: [],
  statements: [],
  parties: [],
  partyFileRoles: [],
  sdcSourceReceipts: [],
  sdcAllocationHolds: [],
  sdcClientEntries: [],
  clientBalances: [],
  incomingLoanCheques: [],
  officeDeposits: [],
  promoterBatches: [],
  officeFiles: [],
  cashMovements: [],
  officeParties: [],
  officeProfile: { officeName: '', notaryName: '', address: '', wilaya: '', taxId: '' },
} as unknown as WorkspaceSnapshotDto;

// An entry that lives far outside the 500-row snapshot window.
const outsideWindow = entry('SYN-OUTSIDE-WINDOW', {
  status: 'PendingEvidence',
  occurredOn: '2019-03-04',
  evidenceReference: null,
  postedAtUtcUnixMs: null,
  previousBalanceCentimes: null,
  newBalanceCentimes: null,
});

const page: LedgerEntryPageDto = {
  accountCode: 'OPN',
  page: 1,
  pageSize: 50,
  totalCount: 620,
  totalPendingCount: 620,
  totalPostedCount: 12,
  matchingPostedBalanceCentimes: 0,
  accountPostedBalanceCentimes: 10000,
  entries: [outsideWindow],
};

describe('ledger full-history server query (FIN-R05)', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;

  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    setSessionToken('SYN-TOKEN');
  });

  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
    setSessionToken(null);
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  const renderSection = async () => {
    vi.useFakeTimers();
    await act(async () => {
      root.render(
        <LedgerAndReconciliationSection snapshot={snapshot} mode="treasury" onUpdated={() => {}} onError={() => {}} />
      );
    });
  };

  // Numbers render inside LTR isolation marks; strip them before matching text.
  const text = () => (container.textContent ?? '').replace(/[\u2066\u2069\u200E\u200F]/g, '');

  // The panel debounces server queries; settle the timer inside act().
  const settleDebounce = async () => {
    await act(async () => {
      await vi.advanceTimersByTimeAsync(300);
    });
  };

  const toggle = (): HTMLInputElement => {
    const boxes = [...container.querySelectorAll('input[type="checkbox"]')];
    const box = boxes.find((b) => b.closest('label')?.textContent?.includes('كامل السجل'));
    if (!box) throw new Error('full-history toggle not rendered');
    return box as HTMLInputElement;
  };

  it('states the visible-window limit before any search is requested', async () => {
    const query = vi.spyOn(comptaApi, 'queryLedgerEntries');
    await renderSection();

    expect(query).not.toHaveBeenCalled();
    expect(container.textContent).toContain('أحدث 500 حركة فقط');
  });

  it('reaches pending entries outside the 500-row window through the server', async () => {
    const query = vi.spyOn(comptaApi, 'queryLedgerEntries').mockResolvedValue(page);
    await renderSection();

    // The out-of-window entry is invisible in the snapshot window.
    expect(container.textContent).not.toContain('SYN-OUTSIDE-WINDOW');

    await act(async () => {
      toggle().click();
    });
    await settleDebounce();

    expect(query).toHaveBeenCalledTimes(1);
    expect(query.mock.calls[0][0]).toMatchObject({ accountCode: 'OPN', page: 1, pageSize: 50 });
    expect(container.textContent).toContain('SYN-OUTSIDE-WINDOW');
    // Whole-account totals, not the size of the page.
    expect(text()).toContain('620');
    expect(text()).toContain('صفحة 1/13');
  });

  it('renders an em dash instead of a fake zero running balance on filtered pages', async () => {
    vi.spyOn(comptaApi, 'queryLedgerEntries').mockResolvedValue(page);
    await renderSection();
    await act(async () => {
      toggle().click();
    });
    await settleDebounce();

    const row = [...container.querySelectorAll('tr')].find((tr) => tr.textContent?.includes('SYN-OUTSIDE-WINDOW'));
    expect(row).toBeTruthy();
    const cells = [...(row as HTMLTableRowElement).querySelectorAll('td')];
    // Last two columns are previous/new running balance.
    expect(cells.at(-2)?.textContent?.trim()).toBe('—');
    expect(cells.at(-1)?.textContent?.trim()).toBe('—');
    expect(cells.at(-1)?.textContent).not.toContain('0.00');
  });

  it('waits for the filter to settle before querying, so typing does not flood the server', async () => {
    vi.useFakeTimers();
    try {
      const query = vi.spyOn(comptaApi, 'queryLedgerEntries').mockResolvedValue(page);
      await act(async () => {
        root.render(
          <LedgerAndReconciliationSection snapshot={snapshot} mode="treasury" onUpdated={() => {}} onError={() => {}} />
        );
      });

      await act(async () => {
        toggle().click();
      });
      // Toggle alone triggers the debounce, not the request.
      expect(query).not.toHaveBeenCalled();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(299);
      });
      expect(query).not.toHaveBeenCalled();

      await act(async () => {
        await vi.advanceTimersByTimeAsync(1);
      });
      expect(query).toHaveBeenCalledTimes(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it('pages forward with the same filters instead of resetting to page 1', async () => {
    const query = vi.spyOn(comptaApi, 'queryLedgerEntries').mockImplementation(async (params) => ({
      ...page,
      page: params.page ?? 1,
      entries: [outsideWindow],
    }));
    await renderSection();
    await act(async () => {
      toggle().click();
    });
    await settleDebounce();

    const next = [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'التالي');
    await act(async () => {
      next!.click();
    });

    expect(query).toHaveBeenCalledTimes(2);
    expect(query.mock.calls[1][0]).toMatchObject({ accountCode: 'OPN', page: 2, pageSize: 50 });
    expect(text()).toContain('صفحة 2/13');
  });
});
