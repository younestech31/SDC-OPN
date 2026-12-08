export type AccountCode = 'OPN' | 'SDC';
export type LedgerDirection = 'Receipt' | 'Disbursement';
export type LedgerEntryStatus = 'PendingEvidence' | 'Posted';
export type OfficeFileStatus = 'Open' | 'Closed' | 'Archived';
export type PaymentMethod =
  | 'Cash'
  | 'BankTransfer'
  | 'Cheque'
  | 'CertifiedCheque'
  | 'Card'
  | 'Other'
  | 'Unknown';
export type FundPool = 'OfficeOwn' | 'ClientHeld';
export type SettlementStatus = 'Pending' | 'Confirmed' | 'Rejected';
export type LegacyPartyRole = 'Buyer' | 'Seller' | 'Borrower' | 'Promoter' | 'Creditor' | 'Representative' | 'Other';
export type PartyType = 'Individual' | 'Organization';
export type PartyFileRoleType = 'Client' | 'Depositor' | 'RightsHolder' | 'Beneficiary' | 'Promoter' | 'Bank' | 'TaxCollector' | 'Other';
export type SdcClientEntryType = 'Allocation' | 'Payment' | 'Correction';
export type LoanChequeEventType = 'Received' | 'Deposited' | 'PendingCollection' | 'Collected' | 'Returned' | 'Rejected' | 'Cancelled';
export type DepositStatus = 'PendingTaxVerification' | 'TaxVerified' | 'SettlementPrepared' | 'Settled' | 'Cancelled';
export type DepositChequeType = 'Tax' | 'Net';
export type ChequeLifecycleEventType = 'Issued' | 'Delivered' | 'Cleared' | 'Returned' | 'Rejected' | 'Cancelled';
export type PromoterBatchStatus = 'Draft' | 'Approved' | 'Cancelled';
export type PromoterLineDecision = 'Included' | 'Excluded' | 'Deferred';
export type PromoterCandidateSourceType = 'BankLoanAllocation' | 'ClientReceiptAllocation' | 'DepositNet';

export interface TreasuryAccountDto {
  id: string;
  code: AccountCode;
  displayName: string;
  isActive: boolean;
  balanceCentimes: number;
  pendingCount: number;
  postedCount: number;
}

export interface LedgerEntryDto {
  id: string;
  treasuryAccountId: string;
  accountCode: AccountCode;
  direction: LedgerDirection;
  amountCentimes: number;
  occurredOn: string;
  recordedAtUtcUnixMs: number;
  status: LedgerEntryStatus;
  reference: string | null;
  evidenceReference: string | null;
  notes: string | null;
  postedAtUtcUnixMs: number | null;
  paymentMethod: PaymentMethod | null;
  /** الرصيد السابق ← الحركة ← الرصيد الجديد (posted running balance) */
  // null = no continuous running-balance context (filtered/paged server query)
  previousBalanceCentimes: number | null;
  newBalanceCentimes: number | null;
}

export interface OfficeProfileDto {
  officeName: string;
  notaryName: string;
  address: string;
  wilaya: string;
  taxId: string;
  updatedAtUtcUnixMs: number;
}

export interface AuditLogEntryDto {
  id: string;
  occurredAtUtcUnixMs: number;
  action: string;
  entityType: string | null;
  entityId: string | null;
  detail: string | null;
  outcome: 'Success' | 'Failure';
  httpStatus: number | null;
}

export type NotificationSeverity = 'Info' | 'Warning' | 'Critical';

export interface LedgerEntryPageDto {
  accountCode: AccountCode;
  page: number;
  pageSize: number;
  totalCount: number;
  totalPendingCount: number;
  totalPostedCount: number;
  matchingPostedBalanceCentimes: number;
  accountPostedBalanceCentimes: number;
  entries: LedgerEntryDto[];
}

export interface NotificationDto {
  id: string;
  kind: string;
  severity: NotificationSeverity;
  title: string;
  body: string;
  entityType: string | null;
  entityId: string | null;
  createdAtUtcUnixMs: number;
  readAtUtcUnixMs: number | null;
  dueOn: string | null;
}

export interface NotificationListDto {
  notifications: NotificationDto[];
  unreadCount: number;
}

export type DocumentTemplateCategory = 'Statement' | 'Letter' | 'Report' | 'Notice' | 'Form';

export interface DocumentTemplateDto {
  id: string;
  code: string;
  name: string;
  category: DocumentTemplateCategory;
  paperSize: 'A4' | 'A5';
  orientation: 'Portrait' | 'Landscape';
  bodyHtml: string;
  isActive: boolean;
  version: number;
  createdAtUtcUnixMs: number;
  updatedAtUtcUnixMs: number;
}

export interface DocumentCatalogFieldDto {
  key: string;
  label: string;
}

export interface DocumentCatalogDatasetColumnDto {
  key: string;
  header: string;
  isNumeric: boolean;
}

export interface DocumentCatalogDatasetDto {
  datasetKey: string;
  label: string;
  columns: DocumentCatalogDatasetColumnDto[];
}

export interface DocumentCatalogTypeDto {
  documentType: string;
  title: string;
  displayName: string;
  defaultCategory: DocumentTemplateCategory;
  defaultPaperSize: 'A4' | 'A5';
  defaultOrientation: 'Portrait' | 'Landscape';
  requiresTargetId: boolean;
  targetKind: string;
  sourceEntityType: string;
  requiresAccountCode: boolean;
  defaultComponentsJson: string;
  allowedFields: DocumentCatalogFieldDto[];
  allowedDatasets: DocumentCatalogDatasetDto[];
}

export type TemplateVersionStatus = 'Draft' | 'Approved' | 'Retired';

export interface DocumentTemplateVersionDto {
  id: string;
  templateId: string;
  versionNumber: number;
  status: TemplateVersionStatus;
  documentType: string;
  title: string;
  paperSize: 'A4' | 'A5';
  orientation: 'Portrait' | 'Landscape';
  componentsJson: string;
  notes: string | null;
  createdAtUtcUnixMs: number;
  approvedAtUtcUnixMs: number | null;
}

export interface DocumentPreviewResultDto {
  pdfBase64: string;
  contentType: string;
  fileName: string;
  documentType: string;
  templateId: string | null;
  templateVersionId: string | null;
  templateVersionNumber: number;
  paperSize: 'A4' | 'A5';
  orientation: 'Portrait' | 'Landscape';
  warnings: string[];
}

export type IssuedDocumentStatus = 'Issued' | 'Superseded';

export interface IssuedDocumentSummaryDto {
  id: string;
  documentNumber: string;
  documentType: string;
  templateId: string;
  templateVersionId: string;
  templateVersionNumber: number;
  sourceEntityType: string;
  sourceEntityId: string;
  accountCode: string | null;
  sizeBytes: number;
  sha256: string;
  status: IssuedDocumentStatus;
  revisesDocumentId: string | null;
  revisionReason: string | null;
  issuedAtUtcUnixMs: number;
}

export interface IssuedDocumentResultDto {
  id: string;
  documentNumber: string;
  documentType: string;
  templateId?: string;
  templateVersionId?: string;
  sha256: string;
  sizeBytes?: number;
  status: IssuedDocumentStatus;
  issuedAtUtcUnixMs?: number;
  revisesDocumentId: string | null;
  revisionReason?: string | null;
}

export interface DocumentEventDto {
  id: string;
  issuedDocumentId: string | null;
  templateVersionId: string | null;
  eventType: string;
  detail: string | null;
  occurredAtUtcUnixMs: number;
}

export interface TreasuryStatementLineDto {
  id: string;
  statementId: string;
  treasuryAccountId: string;
  direction: LedgerDirection;
  amountCentimes: number;
  occurredOn: string;
  reference: string | null;
  description: string | null;
  matchedLedgerEntryId: string | null;
  matchedLedgerLabel: string | null;
}

export interface TreasuryStatementDto {
  id: string;
  treasuryAccountId: string;
  accountCode: AccountCode;
  reference: string;
  periodStart: string;
  periodEnd: string;
  openingBalanceCentimes: number;
  closingBalanceCentimes: number;
  recordedAtUtcUnixMs: number;
  lines: TreasuryStatementLineDto[];
  matchedCount: number;
  unmatchedLineCount: number;
  postedInPeriodCount: number;
  unmatchedLedgerEntryCount: number;
  expectedClosingCentimes: number;
  differenceCentimes: number;
}

export interface PartyDto {
  id: string;
  displayName: string;
  partyType: PartyType;
  notes: string | null;
  createdAtUtcUnixMs: number;
}

export interface PartyFileRoleDto {
  id: string;
  partyId: string;
  partyName: string;
  officeFileId: string;
  officeFileReference: string;
  role: PartyFileRoleType;
  createdAtUtcUnixMs: number;
}

export interface SdcSourceReceiptDto {
  id: string;
  occurredOn: string;
  amountCentimes: number;
  reference: string | null;
  evidenceReference: string | null;
  notes: string | null;
  allocatedCentimes: number;
  heldCentimes: number;
  availableCentimes: number;
  linkedLoanChequeNumber: string | null;
  linkedDepositReference: string | null;
}

export interface SdcAllocationHoldReleaseDto {
  id: string;
  holdId: string;
  amountCentimes: number;
  reason: string;
  releasedAtUtcUnixMs: number;
}

export interface SdcAllocationHoldDto {
  id: string;
  treasuryAccountId: string;
  sourceLedgerEntryId: string;
  sourceReference: string | null;
  amountCentimes: number;
  releasedCentimes: number;
  remainingCentimes: number;
  reason: string;
  createdAtUtcUnixMs: number;
  releases: SdcAllocationHoldReleaseDto[];
}

export interface SdcClientLedgerEntryDto {
  id: string;
  partyId: string;
  partyName: string;
  sourceLedgerEntryId: string;
  sourceReference: string | null;
  entryType: SdcClientEntryType;
  direction: LedgerDirection;
  amountCentimes: number;
  occurredOn: string;
  recordedAtUtcUnixMs: number;
  reference: string | null;
  notes: string | null;
  reversesEntryId: string | null;
  isReversed: boolean;
  officeFileId: string | null;
  officeFileReference: string | null;
  promoterPartyId: string | null;
  promoterName: string | null;
  rightsHolderPartyId: string | null;
  rightsHolderName: string | null;
  projectReference: string | null;
  propertyUnitReference: string | null;
}

export interface ClientBalanceSummaryDto {
  partyId: string;
  partyName: string;
  partyType: PartyType;
  balanceCentimes: number;
  allocationsCentimes: number;
  paymentsCentimes: number;
}

export interface IncomingLoanChequeEventDto {
  id: string;
  chequeId: string;
  sequence: number;
  eventType: LoanChequeEventType;
  occurredAtUtcUnixMs: number;
  recordedAtUtcUnixMs: number;
  reference: string | null;
  notes: string | null;
  sdcLedgerEntryId: string | null;
}

export interface IncomingLoanChequeDto {
  id: string;
  bankPartyId: string;
  bankName: string;
  chequeNumber: string;
  chequeDate: string;
  approvedLoanAmountCentimes: number;
  releasedLoanAmountCentimes: number;
  chequeAmountCentimes: number;
  borrowerPartyId: string;
  borrowerName: string;
  officeFileId: string;
  officeFileReference: string;
  promoterPartyId: string | null;
  promoterName: string | null;
  loanReference: string;
  projectReference: string | null;
  propertyUnitReference: string | null;
  receivedAtUtcUnixMs: number;
  currentStatus: LoanChequeEventType;
  collectedSdcEntryId: string | null;
  events: IncomingLoanChequeEventDto[];
}

export interface DepositSettlementChequeEventDto {
  id: string;
  chequeId: string;
  sequence: number;
  eventType: ChequeLifecycleEventType;
  occurredAtUtcUnixMs: number;
  recordedAtUtcUnixMs: number;
  chequeNumber: string | null;
  chequeDate: string | null;
  evidenceReference: string | null;
  notes: string | null;
  treasuryLedgerEntryId: string | null;
}

export interface DepositSettlementChequeBatchEventDto {
  id: string;
  chequeId: string;
  sequence: number;
  eventType: 'ConsolidatedIntoPromoterBatch' | 'PaidThroughPromoterBatch';
  occurredAtUtcUnixMs: number;
  promoterPaymentBatchId: string;
  promoterPaymentBatchLineId: string;
  promoterPaymentChequeId: string | null;
  evidenceReference: string | null;
}

export interface DepositSettlementChequeDto {
  id: string;
  settlementId: string;
  treasuryAccountId: string;
  accountCode: AccountCode;
  payeePartyId: string;
  payeeName: string;
  chequeType: DepositChequeType;
  amountCentimes: number;
  currentStatus: string;
  isBatchConsolidated: boolean;
  consolidatedBatchId: string | null;
  events: DepositSettlementChequeEventDto[];
  batchEvents: DepositSettlementChequeBatchEventDto[];
}

export interface OfficeDepositDto {
  id: string;
  treasuryAccountId: string;
  accountCode: AccountCode;
  officeFileId: string;
  officeFileReference: string;
  depositorPartyId: string;
  depositorName: string;
  rightsHolderPartyId: string;
  rightsHolderName: string;
  beneficiaryPartyId: string | null;
  beneficiaryName: string | null;
  originalAmountCentimes: number;
  occurredOn: string;
  reference: string;
  notes: string | null;
  sourceLedgerEntryId: string | null;
  status: DepositStatus;
  createdAtUtcUnixMs: number;
  taxVerification: {
    id: string;
    documentReference: string;
    documentDate: string;
    taxOfficePartyId: string;
    taxOfficeName: string;
    documentedDebtAmountCentimes: number;
    notes: string | null;
    verifiedAtUtcUnixMs: number;
  } | null;
  settlement: {
    id: string;
    originalAmountCentimes: number;
    taxAmountCentimes: number;
    netAmountCentimes: number;
    createdAtUtcUnixMs: number;
    cheques: DepositSettlementChequeDto[];
  } | null;
}

export interface PromoterEligibleItemDto {
  candidateKey: string;
  sourceType: PromoterCandidateSourceType;
  allocationEntryId: string | null;
  depositId: string | null;
  settlementChequeId: string | null;
  sourceLedgerEntryId: string;
  clientPartyId: string | null;
  clientName: string | null;
  officeFileId: string;
  officeFileReference: string;
  projectReference: string | null;
  propertyUnitReference: string | null;
  sourceDate: string;
  allocationDate: string | null;
  sourceReference: string;
  fundingReference: string | null;
  fundingPartyName: string | null;
  sourceAmountCentimes: number;
  originalAllocatedAmountCentimes: number;
  correctedAmountCentimes: number;
  reservedCentimes: number;
  availableAmountCentimes: number;
}

export interface PromoterBlockedItemDto {
  kind: string;
  reference: string;
  officeFileReference: string | null;
  amountCentimes: number;
  reason: string;
}

export interface PromoterEligibilityResultDto {
  promoterPartyId: string;
  promoterName: string;
  periodStart: string;
  periodEnd: string;
  eligibleItems: PromoterEligibleItemDto[];
  blockedItems: PromoterBlockedItemDto[];
  totalEligibleCentimes: number;
}

export interface PromoterBatchLineDto {
  id: string;
  batchId: string;
  lineKind: 'Allocation' | 'DepositNet';
  allocationEntryId: string | null;
  depositId: string | null;
  settlementChequeId: string | null;
  sourceLedgerEntryId: string;
  clientName: string | null;
  officeFileId: string;
  officeFileReference: string;
  projectReference: string | null;
  propertyUnitReference: string | null;
  sourceDate: string;
  allocationDate: string | null;
  sourceReference: string;
  fundingReference: string | null;
  fundingPartyName: string | null;
  sourceAmountCentimes: number;
  originalAllocatedAmountCentimes: number;
  correctedAmountCentimes: number;
  reservedBeforeDraftCentimes: number;
  availableAtDraftCentimes: number;
  proposedAmountCentimes: number;
  correctedAtApprovalCentimes: number | null;
  reservedAtApprovalCentimes: number | null;
  availableAtApprovalCentimes: number | null;
  decision: PromoterLineDecision;
  reviewReason: string | null;
}

export interface PromoterPaymentChequeEventDto {
  id: string;
  chequeId: string;
  sequence: number;
  eventType: ChequeLifecycleEventType;
  occurredAtUtcUnixMs: number;
  recordedAtUtcUnixMs: number;
  evidenceReference: string | null;
  notes: string | null;
  treasuryLedgerEntryId: string | null;
}

export interface PromoterPaymentChequeDto {
  id: string;
  batchId: string;
  treasuryAccountId: string;
  payeePartyId: string;
  payeeName: string;
  chequeNumber: string;
  chequeDate: string;
  amountCentimes: number;
  issuedAtUtcUnixMs: number;
  currentStatus: ChequeLifecycleEventType;
  events: PromoterPaymentChequeEventDto[];
}

export interface PromoterBatchDto {
  id: string;
  promoterPartyId: string;
  promoterName: string;
  treasuryAccountId: string;
  periodStart: string;
  periodEnd: string;
  status: PromoterBatchStatus;
  totalAmountCentimes: number;
  createdAtUtcUnixMs: number;
  approvedAtUtcUnixMs: number | null;
  lines: PromoterBatchLineDto[];
  cheque: PromoterPaymentChequeDto | null;
}

export interface PromoterReportSnapshotDto {
  batchId: string;
  promoterName: string;
  treasuryAccountName: string;
  periodStart: string;
  periodEnd: string;
  approvedAtUtcUnixMs: number;
  chequeNumber: string;
  chequeDate: string;
  chequeStatus: ChequeLifecycleEventType;
  totalAmountCentimes: number;
  includedLineCount: number;
  includedLines: PromoterBatchLineDto[];
}

export interface OfficeFileDto {
  id: string;
  reference: string;
  title: string;
  openedOn: string;
  status: OfficeFileStatus;
  createdAtUtcUnixMs: number;
}

export interface CashMovementDto {
  id: string;
  officeFileId: string | null;
  officeFileReference: string | null;
  kind: LedgerDirection;
  paymentMethod: PaymentMethod;
  fundPool: FundPool;
  settlementStatus: SettlementStatus;
  settlementNote: string | null;
  settledAtUtcUnixMs: number | null;
  reference: string | null;
  notes: string | null;
  amountCentimes: number;
  occurredOn: string;
  recordedAtUtcUnixMs: number;
}

export interface OfficePartyDto {
  id: string;
  officeFileId: string | null;
  officeFileReference: string | null;
  fullName: string;
  role: LegacyPartyRole;
  createdAtUtcUnixMs: number;
}

export interface WorkspaceSnapshotDto {
  kpis: {
    totalFiles: number;
    openFiles: number;
    totalMovements: number;
  };
  accounts: TreasuryAccountDto[];
  opnLedgerEntries: LedgerEntryDto[];
  sdcLedgerEntries: LedgerEntryDto[];
  statements: TreasuryStatementDto[];
  parties: PartyDto[];
  partyFileRoles: PartyFileRoleDto[];
  sdcSourceReceipts: SdcSourceReceiptDto[];
  sdcAllocationHolds: SdcAllocationHoldDto[];
  sdcClientEntries: SdcClientLedgerEntryDto[];
  clientBalances: ClientBalanceSummaryDto[];
  incomingLoanCheques: IncomingLoanChequeDto[];
  officeDeposits: OfficeDepositDto[];
  promoterBatches: PromoterBatchDto[];
  officeFiles: OfficeFileDto[];
  cashMovements: CashMovementDto[];
  officeParties: OfficePartyDto[];
  officeProfile: OfficeProfileDto;
}

// --- Attachments (schema v20, SEC-06) ---
export interface AttachmentDto {
  id: string;
  linkedType: string;
  linkedId: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  createdAtUtcUnixMs: number;
}

export interface AttachmentListDto {
  attachments: AttachmentDto[];
}
