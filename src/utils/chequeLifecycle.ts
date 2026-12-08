/**
 * Presentation guard, mirroring current server transition rules. The server
 * still validates every event and its evidence/ledger constraints. Unknown
 * statuses fail closed; update the contract tests when server rules change.
 */
export type ChequeKind = 'incoming' | 'settlement' | 'promoter';

const transitions: Readonly<Record<ChequeKind, Readonly<Record<string, readonly string[]>>>> = {
  incoming: {
    Received: ['Deposited', 'Rejected', 'Cancelled'],
    Deposited: ['PendingCollection', 'Returned'],
    PendingCollection: ['Collected', 'Returned'],
    Returned: ['Deposited'],
    Collected: [], Rejected: [], Cancelled: [],
  },
  settlement: {
    Draft: ['Issued'],
    Issued: ['Delivered', 'Returned', 'Rejected', 'Cancelled'],
    Delivered: ['Cleared', 'Returned', 'Rejected'],
    Returned: ['Issued'], Rejected: ['Issued'],
    Cleared: [], Cancelled: [], ConsolidatedIntoPromoterBatch: [], PaidThroughPromoterBatch: [],
  },
  promoter: {
    Issued: ['Delivered', 'Returned', 'Rejected', 'Cancelled'],
    Delivered: ['Cleared', 'Returned', 'Rejected'],
    Cleared: [], Returned: [], Rejected: [], Cancelled: [],
  },
};

export function allowedChequeEvents(kind: ChequeKind, status: string): readonly string[] {
  return Object.hasOwn(transitions[kind], status) ? transitions[kind][status] : [];
}

export interface ChequeHistoryEvent {
  id: string;
  sequence: number;
  eventType: string;
  occurredAtUtcUnixMs: number;
}

/** Sequence, not date, orders standard and batch events in a settlement. */
export function sortChequeHistory(events: readonly ChequeHistoryEvent[]): ChequeHistoryEvent[] {
  return [...events].sort((a, b) => a.sequence - b.sequence);
}
