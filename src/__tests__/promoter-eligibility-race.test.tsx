// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi } from '../api/client.js';
import { DepositsAndPromoterSection } from '../components/sections/DepositsAndPromoterSection.js';
import type { PromoterEligibilityResultDto, WorkspaceSnapshotDto } from '../types/compta.js';

const snapshot = { parties: [{ id: 'p1', displayName: 'SYN A' }, { id: 'p2', displayName: 'SYN B' }],
  officeDeposits: [], promoterBatches: [], sdcSourceReceipts: [], opnLedgerEntries: [], sdcLedgerEntries: [],
} as unknown as WorkspaceSnapshotDto;
const result = (criteria: { promoterPartyId: string; periodStart: string; periodEnd: string }): PromoterEligibilityResultDto => ({
  ...criteria, promoterName: 'SYN A', totalEligibleCentimes: 10000, blockedItems: [],
  eligibleItems: [{ candidateKey: 'synthetic', sourceType: 'ClientReceiptAllocation', clientName: 'SYN client',
    officeFileReference: 'SYN file', sourceReference: 'SYN ref', sourceAmountCentimes: 10000, availableAmountCentimes: 10000 }],
} as unknown as PromoterEligibilityResultDto);

describe('promoter eligibility criteria and request races', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;
  const onError = vi.fn();
  beforeEach(async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div'); document.body.appendChild(container); root = createRoot(container);
    onError.mockClear();
    await act(async () => root.render(<DepositsAndPromoterSection snapshot={snapshot} mode="promoter" onUpdated={vi.fn()} onError={onError} />));
  });
  afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.restoreAllMocks(); });
  const form = () => container.querySelector('form')!;
  const promoter = () => form().querySelector('select')!;
  const dates = () => [...form().querySelectorAll('input[type=date]')];
  const selectPromoter = async (id: string) => act(async () => { promoter().value = id; promoter().dispatchEvent(new Event('change', { bubbles: true })); });
  const changeDate = async (index: number, value: string) => act(async () => {
    const input = dates()[index];
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  });
  const extract = async () => act(async () => { form().dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
  const draftButton = () => [...container.querySelectorAll('button')].find(b => b.textContent?.includes('إنشاء مسودة دفعة'));

  it.each(['promoter', 'start', 'end'])('invalidates the result and its selection when %s changes', async field => {
    const extractSpy = vi.spyOn(comptaApi, 'extractPromoterEligibility').mockImplementation(async criteria => ({ eligibility: result(criteria) }));
    const createSpy = vi.spyOn(comptaApi, 'createPromoterBatch');
    await selectPromoter('p1'); await extract();
    expect(draftButton()).toBeDefined();
    const checkbox = container.querySelector('input[aria-label="اختيار مستحق SYN client — SYN file — SYN ref"]') as HTMLInputElement;
    expect(checkbox.checked).toBe(true);
    if (field === 'promoter') await selectPromoter('p2');
    if (field === 'start') await changeDate(0, '2025-01-01');
    if (field === 'end') await changeDate(1, '2025-12-31');
    expect(draftButton()).toBeUndefined();
    expect(createSpy).not.toHaveBeenCalled();
    expect(extractSpy).toHaveBeenCalledTimes(1);
  });

  it('blocks a stale create click in the same event turn as a criteria change', async () => {
    vi.spyOn(comptaApi, 'extractPromoterEligibility').mockImplementation(async criteria => ({ eligibility: result(criteria) }));
    const createSpy = vi.spyOn(comptaApi, 'createPromoterBatch');
    await selectPromoter('p1'); await extract();
    const button = draftButton()!;
    await act(async () => {
      promoter().value = 'p2'; promoter().dispatchEvent(new Event('change', { bubbles: true }));
      button.click();
    });
    expect(createSpy).not.toHaveBeenCalled();
    expect(draftButton()).toBeUndefined();
  });

  it('discards an in-flight result even when the criterion changes back', async () => {
    let resolve!: (value: { eligibility: PromoterEligibilityResultDto }) => void;
    let criteria!: { promoterPartyId: string; periodStart: string; periodEnd: string };
    vi.spyOn(comptaApi, 'extractPromoterEligibility').mockImplementation(c => { criteria = c; return new Promise(done => { resolve = done; }); });
    await selectPromoter('p1'); await extract();
    await selectPromoter('p2'); await selectPromoter('p1');
    await act(async () => resolve({ eligibility: result(criteria) }));
    expect(draftButton()).toBeUndefined();
    expect(onError).not.toHaveBeenCalled();
  });

  it('rejects a result for a different promoter or period', async () => {
    vi.spyOn(comptaApi, 'extractPromoterEligibility').mockImplementation(async criteria => ({ eligibility: result({ ...criteria, promoterPartyId: 'p2' }) }));
    await selectPromoter('p1'); await extract();
    expect(draftButton()).toBeUndefined();
    expect(onError).toHaveBeenCalledWith(expect.stringContaining('مطابقة نتائج الأهلية'));
  });

  it('removes the old result when a new extraction fails', async () => {
    const spy = vi.spyOn(comptaApi, 'extractPromoterEligibility').mockImplementation(async criteria => ({ eligibility: result(criteria) }));
    await selectPromoter('p1'); await extract(); expect(draftButton()).toBeDefined();
    spy.mockRejectedValueOnce(new Error('تعذر الاتصال'));
    await extract(); expect(draftButton()).toBeUndefined();
    expect(onError).toHaveBeenCalledWith('تعذر الاتصال');
  });
});
