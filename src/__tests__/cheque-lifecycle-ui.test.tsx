// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import { comptaApi } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

vi.mock('../components/sections/SubledgerAndLoansSection.js', () => ({ SubledgerAndLoansSection: () => null }));
import { ChequesSection } from '../components/sections/ChequesSection.js';

const event = (id: string, sequence: number, eventType: string) => ({ id, sequence, eventType, occurredAtUtcUnixMs: 1796644800000 });
const snapshot = {
  incomingLoanCheques: [
    { id: 'incoming-1', chequeNumber: 'SYN-INC-1', chequeDate: '2026-12-07', chequeAmountCentimes: 10000,
      borrowerName: 'SYN Alice', currentStatus: 'Received', events: [event('received', 1, 'Received')] },
    { id: 'incoming-2', chequeNumber: 'SYN-INC-2', chequeDate: '2026-12-07', chequeAmountCentimes: 20000,
      borrowerName: 'SYN Bob', currentStatus: 'PendingCollection', events: [event('pending', 2, 'PendingCollection'), event('deposited', 1, 'Deposited')] },
  ],
  officeDeposits: [{ settlement: { cheques: [{ id: 'settlement-1', chequeType: 'Net', amountCentimes: 30000, payeeName: 'SYN Clara',
    currentStatus: 'ConsolidatedIntoPromoterBatch', accountCode: 'SDC', events: [],
    batchEvents: [event('batch', 1, 'ConsolidatedIntoPromoterBatch')] }] } }],
  promoterBatches: [], opnLedgerEntries: [], sdcLedgerEntries: [],
} as unknown as WorkspaceSnapshotDto;

describe('cheque lifecycle UI', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;
  const onUpdated = vi.fn(); const onError = vi.fn();
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div'); document.body.appendChild(container); root = createRoot(container);
    await act(async () => root.render(<ChequesSection snapshot={snapshot} onUpdated={onUpdated} onError={onError} />));
  });
  afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.restoreAllMocks(); vi.unstubAllGlobals(); clearToasts(); });
  const choose = async (label: string) => {
    await act(async () => (container.querySelector(`button[aria-label="${label}"]`) as HTMLButtonElement).click());
  };
  const eventSelect = () => [...container.querySelectorAll('select')].find(s => s.querySelector('option[value=""]')?.textContent?.includes('حدث الشيك'))!;

  it('shows actual ordered events and only valid next actions for an incoming cheque', async () => {
    await choose('اختيار شيك قرض وارد SYN-INC-2');
    const history = container.querySelector('section[aria-label="سجل أحداث الشيك"]')!;
    const text = history.textContent!;
    const items = [...history.querySelectorAll('li')];
    expect(items[0].textContent).toContain('مودع');
    expect(items[1].textContent).toContain('بانتظار التحصيل');
    expect([...eventSelect().options].map(o => o.value)).toEqual(['', 'Collected', 'Returned']);
    expect(text).toContain('لا تعني الترحيل أو الدفع');
  });

  it('clears a previously selected event when changing cheque or filters', async () => {
    await choose('اختيار شيك قرض وارد SYN-INC-1');
    const select = eventSelect();
    await act(async () => { select.value = 'Deposited'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    expect(select.value).toBe('Deposited');
    await choose('اختيار شيك قرض وارد SYN-INC-2');
    expect(eventSelect().value).toBe('');
    expect(container.querySelector('input[placeholder^="مرجع الحدث"]')).toBeNull();
    const kindFilter = [...container.querySelectorAll('select')].find(s => s.querySelector('option[value="settlement"]'))!;
    await act(async () => { kindFilter.value = 'settlement'; kindFilter.dispatchEvent(new Event('change', { bubbles: true })); });
    expect(container.querySelector('section[aria-label="سجل أحداث الشيك"]')).toBeNull();
  });

  it('shows consolidated events but offers no individual cheque actions', async () => {
    await choose('اختيار شيك تسوية (ضريبة/صافي) —');
    expect(container.querySelector('section[aria-label="سجل أحداث الشيك"]')?.textContent).toContain('مدمج في دفعة مرقّي');
    expect([...eventSelect().options].map(o => o.value)).toEqual(['']);
    expect(container.textContent).toContain('لا توجد أحداث متاحة لهذه الحالة');
  });

  it('does not send duplicate cheque events in the same event turn', async () => {
    let resolve!: (value: { id: string; snapshot: WorkspaceSnapshotDto }) => void;
    const record = vi.spyOn(comptaApi, 'recordLoanChequeEvent').mockReturnValue(new Promise(done => { resolve = done; }));
    await choose('اختيار شيك قرض وارد SYN-INC-1');
    await act(async () => { const select = eventSelect(); select.value = 'Deposited'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    const form = eventSelect().closest('form')!;
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
    expect(record).toHaveBeenCalledTimes(1);
    await act(async () => resolve({ id: 'SYN', snapshot }));
  });

  it('warns about an uncertain result when recording a cheque event fails', async () => {
    onError.mockClear();
    vi.spyOn(comptaApi, 'recordLoanChequeEvent').mockRejectedValue(new Error('استجابة مفقودة'));
    await choose('اختيار شيك قرض وارد SYN-INC-1');
    await act(async () => { const select = eventSelect(); select.value = 'Deposited'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    await act(async () => eventSelect().closest('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(onError).toHaveBeenCalledWith(expect.stringContaining('لا تكرر الطلب قبل تحديث البيانات'));
    expect(onError).toHaveBeenCalledWith(expect.stringContaining('استجابة مفقودة'));
  });

  it('does not announce success or clear inputs after a malformed success response', async () => {
    onError.mockClear(); onUpdated.mockClear(); clearToasts();
    vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status: 200 })));
    await choose('اختيار شيك قرض وارد SYN-INC-1');
    await act(async () => { const select = eventSelect(); select.value = 'Deposited'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    await act(async () => eventSelect().closest('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(onUpdated).not.toHaveBeenCalled();
    expect(onError).toHaveBeenCalledWith(expect.stringContaining('لا تكرر الطلب'));
    expect(eventSelect().value).toBe('Deposited');
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('blocks a previously selected event after a snapshot changes its current status', async () => {
    await choose('اختيار شيك قرض وارد SYN-INC-1');
    await act(async () => { const select = eventSelect(); select.value = 'Deposited'; select.dispatchEvent(new Event('change', { bubbles: true })); });
    const updated = { ...snapshot, incomingLoanCheques: [
      { ...snapshot.incomingLoanCheques[0], currentStatus: 'Collected' as const }, snapshot.incomingLoanCheques[1],
    ] };
    await act(async () => root.render(<ChequesSection snapshot={updated} onUpdated={onUpdated} onError={onError} />));
    const submit = [...container.querySelectorAll('button')].find(b => b.textContent?.trim() === 'تنفيذ الحدث')!;
    expect(submit.disabled).toBe(true);
    expect(eventSelect().value).toBe('');
  });
});
