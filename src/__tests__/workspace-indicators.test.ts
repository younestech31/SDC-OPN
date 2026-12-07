import { describe, expect, it } from 'vitest';
import type { WorkspaceSnapshotDto } from '../types/compta.js';
import {
  depositStatusLabels, incomingChequeStatusLabels, outgoingChequeStatusLabels,
  promoterBatchStatusLabels, selectWorkspaceIndicators, settlementChequeStatusLabels, statusLabel,
} from '../utils/workspaceIndicators.js';

const snapshot = (overrides: object = {}): WorkspaceSnapshotDto => ({
  accounts: [
    { code: 'OPN', balanceCentimes: 125000, pendingCount: 2, postedCount: 3 },
    { code: 'SDC', balanceCentimes: -42000, pendingCount: 4, postedCount: 5 },
  ],
  officeDeposits: [
    { status: 'PendingTaxVerification' }, { status: 'TaxVerified' },
    { status: 'SettlementPrepared' }, { status: 'Settled' }, { status: 'Cancelled' },
  ],
  promoterBatches: [{ status: 'Draft' }, { status: 'Draft' }, { status: 'Approved' }, { status: 'Cancelled' }],
  ...overrides,
} as unknown as WorkspaceSnapshotDto);

describe('workspace indicators', () => {
  it('keeps account balances and pending counts separate and counts explicit statuses', () => {
    expect(selectWorkspaceIndicators(snapshot())).toEqual({
      accounts: {
        OPN: { balanceCentimes: 125000, pendingCount: 2, postedCount: 3 },
        SDC: { balanceCentimes: -42000, pendingCount: 4, postedCount: 5 },
      },
      unsettledDeposits: 3, promoterDrafts: 2,
    });
  });

  it('distinguishes no snapshot, no account, invalid account and a true zero', () => {
    expect(selectWorkspaceIndicators(null)).toEqual({ accounts: { OPN: null, SDC: null }, unsettledDeposits: null, promoterDrafts: null });
    const result = selectWorkspaceIndicators(snapshot({ accounts: [{ code: 'OPN', balanceCentimes: 0, pendingCount: 0, postedCount: 0 }] }));
    expect(result.accounts.OPN?.balanceCentimes).toBe(0);
    expect(result.accounts.SDC).toBeNull();
    expect(selectWorkspaceIndicators(snapshot({ accounts: [
      { code: 'OPN', balanceCentimes: 1, pendingCount: 0, postedCount: 1 },
      { code: 'OPN', balanceCentimes: 2, pendingCount: 0, postedCount: 1 },
    ] })).accounts.OPN).toBeNull();
    expect(selectWorkspaceIndicators(snapshot({ accounts: [
      { code: 'OPN', balanceCentimes: Number.MAX_SAFE_INTEGER + 1, pendingCount: 0, postedCount: 1 },
    ] })).accounts.OPN).toBeNull();
  });

  it('does not label unknown or missing states as zero', () => {
    const result = selectWorkspaceIndicators(snapshot({ officeDeposits: [{ status: 'FutureStatus' }], promoterBatches: undefined }));
    expect(result.unsettledDeposits).toBeNull();
    expect(result.promoterDrafts).toBeNull();
    expect(selectWorkspaceIndicators(snapshot({ officeDeposits: [], promoterBatches: [] })).unsettledDeposits).toBe(0);
  });

  it('provides explicit labels without interpreting them as transition permissions', () => {
    expect(Object.keys(depositStatusLabels)).toHaveLength(5);
    expect(Object.keys(promoterBatchStatusLabels)).toHaveLength(3);
    expect(Object.keys(incomingChequeStatusLabels)).toHaveLength(7);
    expect(Object.keys(outgoingChequeStatusLabels)).toHaveLength(6);
    expect(Object.keys(settlementChequeStatusLabels)).toHaveLength(9);
    expect(statusLabel(settlementChequeStatusLabels, 'ConsolidatedIntoPromoterBatch')).toBe('مدمج في دفعة مرقّي');
    expect(statusLabel(settlementChequeStatusLabels, 'PaidThroughPromoterBatch')).toBe('مدفوع عبر دفعة مرقّي');
    expect(statusLabel(incomingChequeStatusLabels, 'Posted')).toBeNull();
    expect(statusLabel(incomingChequeStatusLabels, 'toString')).toBeNull();
  });
});
