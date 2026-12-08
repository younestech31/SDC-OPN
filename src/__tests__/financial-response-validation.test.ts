import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

const snapshot = {
  accounts: [], opnLedgerEntries: [], sdcLedgerEntries: [], statements: [], parties: [],
  partyFileRoles: [], sdcSourceReceipts: [], sdcAllocationHolds: [], sdcClientEntries: [],
  clientBalances: [], incomingLoanCheques: [], officeDeposits: [], promoterBatches: [],
  officeFiles: [], cashMovements: [], officeParties: [], officeProfile: {},
  kpis: { totalFiles: 0, openFiles: 0, totalMovements: 0 },
};
const calls = [
  ['loan cheque event', true, () => comptaApi.recordLoanChequeEvent('c', { eventType: 'Deposited' })],
  ['deposit', true, () => comptaApi.recordDeposit({})],
  ['tax', true, () => comptaApi.verifyDepositTax('d', {})],
  ['settlement', true, () => comptaApi.prepareSettlement('d')],
  ['settlement cheque event', true, () => comptaApi.recordSettlementChequeEvent('c', {})],
  ['batch', true, () => comptaApi.createPromoterBatch({ promoterPartyId: 'p', periodStart: '', periodEnd: '', selectedCandidateKeys: [] })],
  ['review', false, () => comptaApi.reviewPromoterBatchLine('b', { lineId: 'l', lineKind: 'Allocation', decision: 'Included' })],
  ['approval', false, () => comptaApi.approvePromoterBatch('b')],
  ['cancellation', false, () => comptaApi.cancelPromoterBatch('b')],
  ['issue cheque', true, () => comptaApi.issuePromoterCheque('b', { chequeNumber: 'SYN', chequeDate: '2026-01-01' })],
  ['promoter cheque event', true, () => comptaApi.recordPromoterChequeEvent('c', { eventType: 'Cleared' })],
] as const;

function response(value: unknown, status = 200): Response {
  return new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json' } });
}

describe('financial mutation response validation', () => {
  beforeEach(() => { clearToasts(); setSessionToken('SYN'); });
  afterEach(() => { vi.unstubAllGlobals(); setSessionToken(null); clearToasts(); });

  it.each(calls)('%s rejects incomplete success without a success toast or retry', async (_name, _hasId, call) => {
    const fetchMock = vi.fn(async () => response({ snapshot: {} }));
    vi.stubGlobal('fetch', fetchMock);
    await expect(call()).rejects.toThrow('تعذر تأكيد استجابة العملية المالية');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it.each(calls)('%s accepts a structurally complete response', async (_name, hasId, call) => {
    vi.stubGlobal('fetch', vi.fn(async () => response(hasId ? { id: 'synthetic-id', snapshot } : { snapshot })));
    await expect(call()).resolves.toMatchObject({ snapshot });
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('does not announce eligibility reads as financial saves', async () => {
    const eligibility = { promoterPartyId: 'p', periodStart: '2026-01-01', periodEnd: '2026-01-31' };
    vi.stubGlobal('fetch', vi.fn(async () => response({ eligibility })));
    await expect(comptaApi.extractPromoterEligibility(eligibility)).resolves.toEqual({ eligibility });
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('requires an id when the endpoint promises one', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => response({ id: '', snapshot })));
    await expect(comptaApi.recordDeposit({})).rejects.toThrow('تعذر تأكيد استجابة العملية المالية');
  });

  it('does not claim failure or retry on a server error after a possible commit', async () => {
    const fetchMock = vi.fn(async () => response({ error: 'تعذر بناء البيانات' }, 500));
    vi.stubGlobal('fetch', fetchMock);
    await expect(comptaApi.approvePromoterBatch('b')).rejects.toThrow('تعذر بناء البيانات');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('rejects unreadable JSON and incomplete snapshot fields', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('{', { status: 200 })));
    await expect(comptaApi.approvePromoterBatch('b')).rejects.toThrow('تعذر تأكيد استجابة العملية المالية');
    vi.stubGlobal('fetch', vi.fn(async () => response({ snapshot: { ...snapshot, promoterBatches: null } })));
    await expect(comptaApi.approvePromoterBatch('b')).rejects.toThrow('تعذر تأكيد استجابة العملية المالية');
  });
});
