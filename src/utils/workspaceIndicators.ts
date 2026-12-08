import type { AccountCode, ChequeLifecycleEventType, DepositStatus, LoanChequeEventType, PromoterBatchStatus, WorkspaceSnapshotDto } from '../types/compta.js';

/** Display vocabulary only. Transition permissions remain the server's responsibility. */
export const depositStatusLabels = {
  PendingTaxVerification: 'بانتظار التحقق الضريبي',
  TaxVerified: 'تم التحقق الضريبي',
  SettlementPrepared: 'أُعدّت التسوية',
  Settled: 'مسوّاة',
  Cancelled: 'ملغاة',
} satisfies Record<DepositStatus, string>;

export const promoterBatchStatusLabels = {
  Draft: 'مسودة',
  Approved: 'معتمدة',
  Cancelled: 'ملغاة',
} satisfies Record<PromoterBatchStatus, string>;

export const incomingChequeStatusLabels = {
  Received: 'مستلم',
  Deposited: 'مودع',
  PendingCollection: 'بانتظار التحصيل',
  Collected: 'محصّل',
  Returned: 'مُعاد',
  Rejected: 'مرفوض',
  Cancelled: 'ملغى',
} satisfies Record<LoanChequeEventType, string>;

export const outgoingChequeStatusLabels = {
  Issued: 'مُصدر',
  Delivered: 'مُسلّم',
  Cleared: 'مخصوم',
  Returned: 'مُعاد',
  Rejected: 'مرفوض',
  Cancelled: 'ملغى',
} satisfies Record<ChequeLifecycleEventType, string>;

// Settlement cheques also have an initial draft and batch-specific statuses.
export const settlementChequeStatusLabels = {
  Draft: 'مسودة',
  ...outgoingChequeStatusLabels,
  ConsolidatedIntoPromoterBatch: 'مدمج في دفعة مرقّي',
  PaidThroughPromoterBatch: 'مدفوع عبر دفعة مرقّي',
} as const;

export function statusLabel(labels: Readonly<Record<string, string>>, status: string): string | null {
  return Object.hasOwn(labels, status) ? labels[status] : null;
}

export interface AccountIndicator {
  balanceCentimes: number;
  pendingCount: number;
  postedCount: number;
}

export interface WorkspaceIndicators {
  accounts: Record<AccountCode, AccountIndicator | null>;
  unsettledDeposits: number | null;
  promoterDrafts: number | null;
}

function accountIndicator(snapshot: WorkspaceSnapshotDto | null, code: AccountCode): AccountIndicator | null {
  if (!snapshot || !Array.isArray(snapshot.accounts)) return null;
  const matches = snapshot.accounts.filter((account) => account.code === code);
  if (matches.length !== 1) return null;
  const { balanceCentimes, pendingCount, postedCount } = matches[0];
  if (!Number.isSafeInteger(balanceCentimes) || !Number.isSafeInteger(pendingCount) || pendingCount < 0 ||
      !Number.isSafeInteger(postedCount) || postedCount < 0) return null;
  return { balanceCentimes, pendingCount, postedCount };
}

function countKnownStatuses<T extends string>(
  values: readonly { status: T }[] | undefined,
  labels: Readonly<Record<T, string>>,
  included: ReadonlySet<T>,
): number | null {
  if (!Array.isArray(values)) return null;
  let count = 0;
  for (const item of values) {
    if (!item || !Object.hasOwn(labels, item.status)) return null;
    if (included.has(item.status)) count++;
  }
  return count;
}

const unsettled = new Set<DepositStatus>(['PendingTaxVerification', 'TaxVerified', 'SettlementPrepared']);
const draft = new Set<PromoterBatchStatus>(['Draft']);

/** Shared by the KPI count and its destination filter. */
export function isUnsettledDepositStatus(status: DepositStatus): boolean {
  return unsettled.has(status);
}

/** No combined OPN/SDC balance, open-cheque definition, or notification count is inferred. */
export function selectWorkspaceIndicators(snapshot: WorkspaceSnapshotDto | null): WorkspaceIndicators {
  return {
    accounts: { OPN: accountIndicator(snapshot, 'OPN'), SDC: accountIndicator(snapshot, 'SDC') },
    unsettledDeposits: countKnownStatuses(snapshot?.officeDeposits, depositStatusLabels, unsettled),
    promoterDrafts: countKnownStatuses(snapshot?.promoterBatches, promoterBatchStatusLabels, draft),
  };
}
