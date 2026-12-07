// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

vi.mock('../components/NotificationBell.js', () => ({ NotificationBell: () => null }));
import { App } from '../App.js';

const snapshot = {
  accounts: [], kpis: { totalFiles: 1, openFiles: 1, totalMovements: 0 },
  parties: [], officeFiles: [], officeParties: [], partyFileRoles: [], sdcSourceReceipts: [],
  incomingLoanCheques: [], statements: [], opnLedgerEntries: [], sdcLedgerEntries: [],
  officeDeposits: [
    { id: 'open', reference: 'SYN-OPEN', status: 'PendingTaxVerification', accountCode: 'SDC', officeFileReference: 'SYN-F1', rightsHolderName: 'Test A', originalAmountCentimes: 10000, taxVerification: null, settlement: null },
    { id: 'settled', reference: 'SYN-SETTLED', status: 'Settled', accountCode: 'OPN', officeFileReference: 'SYN-F2', rightsHolderName: 'Test B', originalAmountCentimes: 20000, taxVerification: null, settlement: null },
  ],
  promoterBatches: [
    { id: 'draft', status: 'Draft', promoterName: 'SYN-DRAFT', totalAmountCentimes: 5000, periodStart: '2026-01-01', periodEnd: '2026-12-01', cheque: null, lines: [] },
    { id: 'approved', status: 'Approved', promoterName: 'SYN-APPROVED', totalAmountCentimes: 6000, periodStart: '2026-01-01', periodEnd: '2026-12-01', cheque: null, lines: [] },
  ],
} as unknown as WorkspaceSnapshotDto;

describe('deposit and promoter worklist navigation', () => {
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

  it('opens unsettled deposits only and does not select an item automatically', async () => {
    const button = [...container.querySelectorAll('button')].find(b => b.textContent?.includes('الودائع غير المسوّاة:'))!;
    await act(async () => button.click());
    expect(document.activeElement?.tagName).toBe('SELECT');
    expect(container.querySelector('[aria-label="اختيار الوديعة SYN-OPEN"]')).not.toBeNull();
    expect(container.querySelector('[aria-label="اختيار الوديعة SYN-SETTLED"]')).toBeNull();
    expect(container.textContent).not.toContain('توثيق الوضعية الجبائية وتسوية الوديعة');
    await act(async () => (container.querySelector('[aria-label="اختيار الوديعة SYN-OPEN"]') as HTMLButtonElement).click());
    expect(container.textContent).toContain('توثيق الوضعية الجبائية وتسوية الوديعة');
  });

  it('opens draft batches only and requires an explicit selection', async () => {
    const button = [...container.querySelectorAll('button')].find(b => b.textContent?.includes('مسودات المرقّين:'))!;
    await act(async () => button.click());
    expect(document.activeElement?.tagName).toBe('SELECT');
    expect(container.textContent).toContain('SYN-DRAFT');
    expect(container.textContent).not.toContain('SYN-APPROVED');
    expect([...container.querySelectorAll('button')].some(b => b.textContent?.includes('اعتماد الدفعة وحجز المبالغ'))).toBe(false);
    const draft = [...container.querySelectorAll('button')].find(b => b.textContent?.includes('SYN-DRAFT'))!;
    expect(draft.getAttribute('aria-pressed')).toBe('false');
    await act(async () => draft.click());
    expect(draft.getAttribute('aria-pressed')).toBe('true');
  });

  it('does not send duplicate or conflicting batch requests in the same event turn', async () => {
    let resolve!: (value: { snapshot: WorkspaceSnapshotDto }) => void;
    const approve = vi.spyOn(comptaApi, 'approvePromoterBatch').mockReturnValue(new Promise(done => { resolve = done; }));
    const cancel = vi.spyOn(comptaApi, 'cancelPromoterBatch');
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('مسودات المرقّين:'))!.click());
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('SYN-DRAFT'))!.click());
    const approveButton = [...container.querySelectorAll('button')].find(b => b.textContent?.includes('اعتماد الدفعة وحجز المبالغ'))!;
    const cancelButton = [...container.querySelectorAll('button')].find(b => b.textContent?.includes('إلغاء المسودة'))!;
    await act(async () => { approveButton.click(); approveButton.click(); cancelButton.click(); });
    expect(approve).toHaveBeenCalledTimes(1);
    expect(cancel).not.toHaveBeenCalled();
    await act(async () => resolve({ snapshot }));
  });

  it('warns that a rejected approval response does not prove the operation failed', async () => {
    vi.spyOn(comptaApi, 'approvePromoterBatch').mockRejectedValue(new Error('تعذر الاتصال'));
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('مسودات المرقّين:'))!.click());
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('SYN-DRAFT'))!.click());
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('اعتماد الدفعة وحجز المبالغ'))!.click());
    expect(container.textContent).toContain('لم يتأكد تنفيذ العملية أو عدم تنفيذها');
    expect(container.textContent).toContain('لا تكرر الطلب قبل تحديث البيانات');
    expect(container.textContent).toContain('تعذر الاتصال');
  });

  it('removes actions when the selected deposit becomes settled on refresh', async () => {
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('الودائع غير المسوّاة:'))!.click());
    await act(async () => (container.querySelector('[aria-label="اختيار الوديعة SYN-OPEN"]') as HTMLButtonElement).click());
    expect(container.textContent).toContain('توثيق الوضعية الجبائية وتسوية الوديعة');
    vi.mocked(comptaApi.getWorkspace).mockResolvedValue({ snapshot: {
      ...snapshot, officeDeposits: snapshot.officeDeposits.map(d => ({ ...d, status: 'Settled' as const })),
    } });
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.trim() === 'تحديث')!.click());
    expect(container.querySelector('[aria-label="اختيار الوديعة SYN-OPEN"]')).toBeNull();
    expect(container.textContent).not.toContain('توثيق الوضعية الجبائية وتسوية الوديعة');
    expect(container.textContent).toContain('لا توجد ودائع مطابقة للمرشح');
  });

  it('does not offer counts for unknown statuses as though they were zero', async () => {
    vi.mocked(comptaApi.getWorkspace).mockResolvedValue({ snapshot: {
      ...snapshot, officeDeposits: [{ status: 'FutureStatus' }] as unknown as WorkspaceSnapshotDto['officeDeposits'],
      promoterBatches: [{ status: 'FutureStatus' }] as unknown as WorkspaceSnapshotDto['promoterBatches'],
    } });
    await act(async () => [...container.querySelectorAll('button')].find(b => b.textContent?.trim() === 'تحديث')!.click());
    const buttons = [...container.querySelectorAll('button')];
    expect(buttons.find(b => b.textContent?.includes('الودائع غير المسوّاة:'))?.disabled).toBe(true);
    expect(buttons.find(b => b.textContent?.includes('مسودات المرقّين:'))?.textContent).toContain('غير متاح');
  });
});
