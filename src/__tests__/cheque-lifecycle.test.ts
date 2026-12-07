import { describe, expect, it } from 'vitest';
import { allowedChequeEvents, sortChequeHistory } from '../utils/chequeLifecycle.js';
import { incomingChequeStatusLabels, outgoingChequeStatusLabels, settlementChequeStatusLabels } from '../utils/workspaceIndicators.js';

describe('cheque lifecycle presentation guard', () => {
  it('matches incoming transitions including returned then redeposited', () => {
    expect(allowedChequeEvents('incoming', 'Received')).toEqual(['Deposited', 'Rejected', 'Cancelled']);
    expect(allowedChequeEvents('incoming', 'Deposited')).toEqual(['PendingCollection', 'Returned']);
    expect(allowedChequeEvents('incoming', 'PendingCollection')).toEqual(['Collected', 'Returned']);
    expect(allowedChequeEvents('incoming', 'Returned')).toEqual(['Deposited']);
    for (const status of ['Collected', 'Rejected', 'Cancelled']) expect(allowedChequeEvents('incoming', status)).toEqual([]);
  });
  it('distinguishes settlement and promoter reissue rules and batch states', () => {
    for (const kind of ['settlement', 'promoter'] as const) {
      expect(allowedChequeEvents(kind, 'Issued')).toEqual(['Delivered', 'Returned', 'Rejected', 'Cancelled']);
      expect(allowedChequeEvents(kind, 'Delivered')).toEqual(['Cleared', 'Returned', 'Rejected']);
      expect(allowedChequeEvents(kind, 'Cleared')).toEqual([]);
      expect(allowedChequeEvents(kind, 'Cancelled')).toEqual([]);
    }
    expect(allowedChequeEvents('settlement', 'Draft')).toEqual(['Issued']);
    expect(allowedChequeEvents('settlement', 'Returned')).toEqual(['Issued']);
    expect(allowedChequeEvents('settlement', 'Rejected')).toEqual(['Issued']);
    expect(allowedChequeEvents('settlement', 'ConsolidatedIntoPromoterBatch')).toEqual([]);
    expect(allowedChequeEvents('settlement', 'PaidThroughPromoterBatch')).toEqual([]);
    expect(allowedChequeEvents('promoter', 'Returned')).toEqual([]);
    expect(allowedChequeEvents('promoter', 'Rejected')).toEqual([]);
  });
  it('fails closed for unknown statuses and inherited object keys', () => {
    for (const kind of ['incoming', 'settlement', 'promoter'] as const) {
      expect(allowedChequeEvents(kind, 'FutureState')).toEqual([]);
      expect(allowedChequeEvents(kind, 'toString')).toEqual([]);
    }
  });
  it('orders event history by sequence without mutating the snapshot', () => {
    const history = [
      { id: 'second', sequence: 2, eventType: 'PaidThroughPromoterBatch', occurredAtUtcUnixMs: 1 },
      { id: 'first', sequence: 1, eventType: 'ConsolidatedIntoPromoterBatch', occurredAtUtcUnixMs: 2 },
    ];
    expect(sortChequeHistory(history).map(e => e.id)).toEqual(['first', 'second']);
    expect(history[0].id).toBe('second');
  });
});

// Contract check against the actual C# transition switches, not a second
// hard-coded expected list. A server rule change must update the UI guard.
describe('presentation guard matches domain transition contracts', () => {
  it('mirrors every server-authorized event for each cheque family', async () => {
    const { readFileSync } = await import('node:fs');
    const { fileURLToPath } = await import('node:url');
    const cases = [
      { kind: 'incoming' as const, file: 'IncomingLoanChequeEvent.cs', prefix: 'IncomingLoanCheque', labels: incomingChequeStatusLabels },
      { kind: 'settlement' as const, file: 'DepositSettlementChequeEvent.cs', prefix: 'DepositSettlementCheque', labels: settlementChequeStatusLabels },
      { kind: 'promoter' as const, file: 'PromoterPaymentChequeEvent.cs', prefix: 'PromoterPaymentCheque', labels: outgoingChequeStatusLabels },
    ];
    for (const { kind, file, prefix, labels } of cases) {
      const path = fileURLToPath(new URL(`../NotaryPro.Domain/Treasury/${file}`, import.meta.url));
      const source = readFileSync(path, 'utf8');
      const pattern = new RegExp(`\\(${prefix}Status\\.(\\w+),\\s*${prefix}EventType\\.(\\w+)\\)\\s*=>\\s*true`, 'g');
      const parsed = [...source.matchAll(pattern)];
      expect(parsed.length).toBeGreaterThan(0);
      for (const status of new Set([...Object.keys(labels), ...parsed.map(match => match[1])])) {
        expect([...allowedChequeEvents(kind, status)].sort()).toEqual(
          parsed.filter(match => match[1] === status).map(match => match[2]).sort(),
        );
      }
    }
  });
});
