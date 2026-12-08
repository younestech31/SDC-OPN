namespace NotaryPro.Web.Contracts;

public sealed record ApiErrorResponse(string Error);

public sealed record HealthStatusResponse(
    string Status,
    string Engine,
    string Cipher,
    int SchemaVersion,
    bool DatabaseExists,
    bool IsUnlocked);

public sealed record AuthStatusResponse(
    bool DatabaseExists,
    bool IsUnlocked);

public sealed record AuthPassphraseRequest(string? Passphrase);

public sealed record AuthTokenSnapshotResponse(
    string Token,
    WorkspaceSnapshotDto Snapshot);

public sealed record AuthLockResponse(bool Locked);

public sealed record SnapshotEnvelope(WorkspaceSnapshotDto Snapshot);

public sealed record IdSnapshotEnvelope(string Id, WorkspaceSnapshotDto Snapshot);

public sealed record BackupExportResponse(
    string FileName,
    long SizeBytes,
    string Sha256,
    string CreatedAtUtc,
    string Base64Content);

public sealed record BackupRestoreInfoDto(
    string? PreservedPreviousPath,
    long SizeBytes,
    string Sha256,
    string RestoredAtUtc);

public sealed record BackupRestoreWebRequest(
    string? Passphrase,
    string? FileBase64);

public sealed record BackupRestoreResponse(
    string Token,
    BackupRestoreInfoDto RestoreInfo,
    WorkspaceSnapshotDto Snapshot);

public sealed record RegisterLedgerEntryWebRequest(
    string? AccountCode,
    string? Direction,
    string? Amount,
    string? OccurredOn,
    string? Reference,
    string? Notes,
    string? PaymentMethod);

public sealed record PostLedgerEntryWebRequest(string? EvidenceReference);

public sealed record CreateStatementWebRequest(
    string? AccountCode,
    string? Reference,
    string? PeriodStart,
    string? PeriodEnd,
    string? OpeningBalance,
    string? ClosingBalance);

public sealed record AddStatementLineWebRequest(
    string? Direction,
    string? Amount,
    string? OccurredOn,
    string? Reference,
    string? Description);

public sealed record MatchStatementLineWebRequest(string? LedgerEntryId);

public sealed record CreatePartyWebRequest(
    string? DisplayName,
    string? PartyType,
    string? Notes);

public sealed record AssignPartyFileRoleWebRequest(
    string? PartyId,
    string? OfficeFileId,
    string? Role);

public sealed record RecordSdcClientEntryWebRequest(
    string? EntryType,
    string? PartyId,
    string? SourceLedgerEntryId,
    string? Amount,
    string? OccurredOn,
    string? OfficeFileId,
    string? PromoterPartyId,
    string? RightsHolderPartyId,
    string? ProjectReference,
    string? PropertyUnitReference,
    string? Reference,
    string? Notes);

public sealed record ReverseSdcClientEntryWebRequest(
    string? OccurredOn,
    string? Notes,
    string? Amount);

public sealed record CreateSdcHoldWebRequest(
    string? SourceLedgerEntryId,
    string? Amount,
    string? Reason);

public sealed record ReleaseSdcHoldWebRequest(
    string? Amount,
    string? Reason);

public sealed record RegisterLoanChequeWebRequest(
    string? BankPartyId,
    string? ChequeNumber,
    string? ChequeDate,
    string? ApprovedLoanAmount,
    string? ReleasedLoanAmount,
    string? ChequeAmount,
    string? BorrowerPartyId,
    string? OfficeFileId,
    string? PromoterPartyId,
    string? LoanReference,
    string? ProjectReference,
    string? PropertyUnitReference);

public sealed record RecordLoanChequeEventWebRequest(
    string? EventType,
    string? Reference,
    string? Notes,
    string? SdcLedgerEntryId);

public sealed record RegisterDepositWebRequest(
    string? AccountCode,
    string? OfficeFileId,
    string? DepositorPartyId,
    string? RightsHolderPartyId,
    string? BeneficiaryPartyId,
    string? OriginalAmount,
    string? OccurredOn,
    string? Reference,
    string? Notes,
    string? SourceLedgerEntryId);

public sealed record VerifyTaxWebRequest(
    string? TaxOfficePartyId,
    string? DocumentReference,
    string? DocumentDate,
    string? DocumentedDebtAmount,
    string? Notes);

public sealed record RecordSettlementChequeEventWebRequest(
    string? EventType,
    string? ChequeNumber,
    string? ChequeDate,
    string? EvidenceReference,
    string? Notes,
    string? TreasuryLedgerEntryId);

public sealed record ExtractPromoterEligibilityWebRequest(
    string? PromoterPartyId,
    string? PeriodStart,
    string? PeriodEnd);

public sealed record PromoterEligibilityEnvelope(PromoterEligibilityResultDto Eligibility);

public sealed record CreatePromoterBatchWebRequest(
    string? PromoterPartyId,
    string? PeriodStart,
    string? PeriodEnd,
    IReadOnlyList<string>? SelectedCandidateKeys);

public sealed record ReviewPromoterBatchLineWebRequest(
    string? LineId,
    string? LineKind,
    string? Decision,
    string? ProposedAmount,
    string? Reason);

public sealed record IssuePromoterChequeWebRequest(
    string? ChequeNumber,
    string? ChequeDate);

public sealed record RecordPromoterChequeEventWebRequest(
    string? EventType,
    string? EvidenceReference,
    string? Notes,
    string? TreasuryLedgerEntryId);

public sealed record PromoterReportEnvelope(PromoterReportSnapshotDto Report);

public sealed record CreateFileWebRequest(
    string? Reference,
    string? Title,
    string? OpenedOn);

public sealed record UpdateFileStatusWebRequest(string? Status);

public sealed record RegisterMovementWebRequest(
    string? OfficeFileId,
    string? Kind,
    string? PaymentMethod,
    string? FundPool,
    string? Amount,
    string? OccurredOn,
    string? Reference,
    string? Notes);

public sealed record SettleMovementWebRequest(
    string? Status,
    string? Note);

public sealed record AddLegacyPartyWebRequest(
    string? OfficeFileId,
    string? FullName,
    string? Role);

// --- Exact 1:1 DTOs with src/types/compta.ts ---

public sealed record WorkspaceKpisDto(
    int TotalFiles,
    int OpenFiles,
    int TotalMovements);

public sealed record TreasuryAccountDto(
    string Id,
    string Code,
    string DisplayName,
    bool IsActive,
    long BalanceCentimes,
    int PendingCount,
    int PostedCount);

public sealed record LedgerEntryDto(
    string Id,
    string TreasuryAccountId,
    string AccountCode,
    string Direction,
    long AmountCentimes,
    string OccurredOn,
    long RecordedAtUtcUnixMs,
    string Status,
    string? Reference,
    string? EvidenceReference,
    string? Notes,
    long? PostedAtUtcUnixMs,
    string? PaymentMethod,
    // Null means "no continuous running-balance context" (filtered/paged query,
    // FIN-R05). The UI renders an em dash instead of a misleading 0.
    long? PreviousBalanceCentimes,
    long? NewBalanceCentimes);

/// <summary>
/// One page of the full treasury ledger (FIN-R05). Totals are whole-account or
/// whole-match counts, so the UI can state what it is not showing.
/// </summary>
public sealed record LedgerEntryPageResponse(
    string AccountCode,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPendingCount,
    int TotalPostedCount,
    long MatchingPostedBalanceCentimes,
    long AccountPostedBalanceCentimes,
    LedgerEntryDto[] Entries);

public sealed record OfficeProfileDto(
    string OfficeName,
    string NotaryName,
    string Address,
    string Wilaya,
    string TaxId,
    long UpdatedAtUtcUnixMs);

public sealed record UpdateOfficeProfileWebRequest(
    string? OfficeName,
    string? NotaryName,
    string? Address,
    string? Wilaya,
    string? TaxId);

public sealed record AuditLogEntryDto(
    string Id,
    long OccurredAtUtcUnixMs,
    string Action,
    string? EntityType,
    string? EntityId,
    string? Detail,
    string Outcome,
    int? HttpStatus);

public sealed record AuditLogListResponse(IReadOnlyList<AuditLogEntryDto> Entries);

public sealed record AuthRekeyWebRequest(string? CurrentPassphrase, string? NewPassphrase);

public sealed record AuthRekeyResponse(bool Rekeyed);

public sealed record NotificationDto(
    string Id,
    string Kind,
    string Severity,
    string Title,
    string Body,
    string? EntityType,
    string? EntityId,
    long CreatedAtUtcUnixMs,
    long? ReadAtUtcUnixMs,
    string? DueOn);

public sealed record NotificationListResponse(
    IReadOnlyList<NotificationDto> Notifications,
    int UnreadCount);

public sealed record DocumentTemplateDto(
    string Id,
    string Code,
    string Name,
    string Category,
    string PaperSize,
    string Orientation,
    string BodyHtml,
    bool IsActive,
    int Version,
    long CreatedAtUtcUnixMs,
    long UpdatedAtUtcUnixMs);

public sealed record DocumentTemplateListResponse(IReadOnlyList<DocumentTemplateDto> Templates);

public sealed record UpdateDocumentTemplateWebRequest(
    string? Id,
    string? Code,
    string? Name,
    string? Category,
    string? PaperSize,
    string? Orientation,
    string? BodyHtml,
    bool? IsActive);

public sealed record CreateTemplateVersionWebRequest(
    string? DocumentType,
    string? Title,
    string? PaperSize,
    string? Orientation,
    string? ComponentsJson,
    string? Notes);

public sealed record PreviewDocumentWebRequest(
    string? DocumentType,
    Guid? TemplateId,
    Guid? TemplateVersionId,
    string? DraftComponentsJson,
    string? PaperSize,
    string? Orientation,
    Guid? TargetId,
    string? AccountCode);

public sealed record IssueDocumentWebRequest(
    string? DocumentType,
    Guid? TemplateId,
    Guid? TemplateVersionId,
    Guid? TargetId,
    string? AccountCode,
    string? IdempotencyKey);

public sealed record ReviseDocumentWebRequest(
    Guid? TemplateVersionId,
    string? RevisionReason,
    string? IdempotencyKey);

public sealed record TreasuryStatementLineDto(
    string Id,
    string StatementId,
    string TreasuryAccountId,
    string Direction,
    long AmountCentimes,
    string OccurredOn,
    string? Reference,
    string? Description,
    string? MatchedLedgerEntryId,
    string? MatchedLedgerLabel);

public sealed record TreasuryStatementDto(
    string Id,
    string TreasuryAccountId,
    string AccountCode,
    string Reference,
    string PeriodStart,
    string PeriodEnd,
    long OpeningBalanceCentimes,
    long ClosingBalanceCentimes,
    long RecordedAtUtcUnixMs,
    IReadOnlyList<TreasuryStatementLineDto> Lines,
    int MatchedCount,
    int UnmatchedLineCount,
    int PostedInPeriodCount,
    int UnmatchedLedgerEntryCount,
    long ExpectedClosingCentimes,
    long DifferenceCentimes);

public sealed record PartyDto(
    string Id,
    string DisplayName,
    string PartyType,
    string? Notes,
    long CreatedAtUtcUnixMs);

public sealed record PartyFileRoleDto(
    string Id,
    string PartyId,
    string PartyName,
    string OfficeFileId,
    string OfficeFileReference,
    string Role,
    long CreatedAtUtcUnixMs);

public sealed record SdcSourceReceiptDto(
    string Id,
    string OccurredOn,
    long AmountCentimes,
    string? Reference,
    string? EvidenceReference,
    string? Notes,
    long AllocatedCentimes,
    long HeldCentimes,
    long AvailableCentimes,
    string? LinkedLoanChequeNumber,
    string? LinkedDepositReference);

public sealed record SdcAllocationHoldReleaseDto(
    string Id,
    string HoldId,
    long AmountCentimes,
    string Reason,
    long ReleasedAtUtcUnixMs);

public sealed record SdcAllocationHoldDto(
    string Id,
    string TreasuryAccountId,
    string SourceLedgerEntryId,
    string? SourceReference,
    long AmountCentimes,
    long ReleasedCentimes,
    long RemainingCentimes,
    string Reason,
    long CreatedAtUtcUnixMs,
    IReadOnlyList<SdcAllocationHoldReleaseDto> Releases);

public sealed record SdcClientLedgerEntryDto(
    string Id,
    string PartyId,
    string PartyName,
    string SourceLedgerEntryId,
    string? SourceReference,
    string EntryType,
    string Direction,
    long AmountCentimes,
    string OccurredOn,
    long RecordedAtUtcUnixMs,
    string? Reference,
    string? Notes,
    string? ReversesEntryId,
    bool IsReversed,
    string? OfficeFileId,
    string? OfficeFileReference,
    string? PromoterPartyId,
    string? PromoterName,
    string? RightsHolderPartyId,
    string? RightsHolderName,
    string? ProjectReference,
    string? PropertyUnitReference);

public sealed record ClientBalanceSummaryDto(
    string PartyId,
    string PartyName,
    string PartyType,
    long BalanceCentimes,
    long AllocationsCentimes,
    long PaymentsCentimes);

public sealed record IncomingLoanChequeEventDto(
    string Id,
    string ChequeId,
    int Sequence,
    string EventType,
    long OccurredAtUtcUnixMs,
    long RecordedAtUtcUnixMs,
    string? Reference,
    string? Notes,
    string? SdcLedgerEntryId);

public sealed record IncomingLoanChequeDto(
    string Id,
    string BankPartyId,
    string BankName,
    string ChequeNumber,
    string ChequeDate,
    long ApprovedLoanAmountCentimes,
    long ReleasedLoanAmountCentimes,
    long ChequeAmountCentimes,
    string BorrowerPartyId,
    string BorrowerName,
    string OfficeFileId,
    string OfficeFileReference,
    string? PromoterPartyId,
    string? PromoterName,
    string LoanReference,
    string? ProjectReference,
    string? PropertyUnitReference,
    long ReceivedAtUtcUnixMs,
    string CurrentStatus,
    string? CollectedSdcEntryId,
    IReadOnlyList<IncomingLoanChequeEventDto> Events);

public sealed record DepositSettlementChequeEventDto(
    string Id,
    string ChequeId,
    int Sequence,
    string EventType,
    long OccurredAtUtcUnixMs,
    long RecordedAtUtcUnixMs,
    string? ChequeNumber,
    string? ChequeDate,
    string? EvidenceReference,
    string? Notes,
    string? TreasuryLedgerEntryId);

public sealed record DepositSettlementChequeBatchEventDto(
    string Id,
    string ChequeId,
    int Sequence,
    string EventType,
    long OccurredAtUtcUnixMs,
    string PromoterPaymentBatchId,
    string PromoterPaymentBatchLineId,
    string? PromoterPaymentChequeId,
    string? EvidenceReference);

public sealed record DepositSettlementChequeDto(
    string Id,
    string SettlementId,
    string TreasuryAccountId,
    string AccountCode,
    string PayeePartyId,
    string PayeeName,
    string ChequeType,
    long AmountCentimes,
    string CurrentStatus,
    bool IsBatchConsolidated,
    string? ConsolidatedBatchId,
    IReadOnlyList<DepositSettlementChequeEventDto> Events,
    IReadOnlyList<DepositSettlementChequeBatchEventDto> BatchEvents);

public sealed record TaxVerificationDto(
    string Id,
    string DocumentReference,
    string DocumentDate,
    string TaxOfficePartyId,
    string TaxOfficeName,
    long DocumentedDebtAmountCentimes,
    string? Notes,
    long VerifiedAtUtcUnixMs);

public sealed record DepositSettlementDto(
    string Id,
    long OriginalAmountCentimes,
    long TaxAmountCentimes,
    long NetAmountCentimes,
    long CreatedAtUtcUnixMs,
    IReadOnlyList<DepositSettlementChequeDto> Cheques);

public sealed record OfficeDepositDto(
    string Id,
    string TreasuryAccountId,
    string AccountCode,
    string OfficeFileId,
    string OfficeFileReference,
    string DepositorPartyId,
    string DepositorName,
    string RightsHolderPartyId,
    string RightsHolderName,
    string? BeneficiaryPartyId,
    string? BeneficiaryName,
    long OriginalAmountCentimes,
    string OccurredOn,
    string Reference,
    string? Notes,
    string? SourceLedgerEntryId,
    string Status,
    long CreatedAtUtcUnixMs,
    TaxVerificationDto? TaxVerification,
    DepositSettlementDto? Settlement);

public sealed record PromoterEligibleItemDto(
    string CandidateKey,
    string SourceType,
    string? AllocationEntryId,
    string? DepositId,
    string? SettlementChequeId,
    string SourceLedgerEntryId,
    string? ClientPartyId,
    string? ClientName,
    string OfficeFileId,
    string OfficeFileReference,
    string? ProjectReference,
    string? PropertyUnitReference,
    string SourceDate,
    string? AllocationDate,
    string SourceReference,
    string? FundingReference,
    string? FundingPartyName,
    long SourceAmountCentimes,
    long OriginalAllocatedAmountCentimes,
    long CorrectedAmountCentimes,
    long ReservedCentimes,
    long AvailableAmountCentimes);

public sealed record PromoterBlockedItemDto(
    string Kind,
    string Reference,
    string? OfficeFileReference,
    long AmountCentimes,
    string Reason);

public sealed record PromoterEligibilityResultDto(
    string PromoterPartyId,
    string PromoterName,
    string PeriodStart,
    string PeriodEnd,
    IReadOnlyList<PromoterEligibleItemDto> EligibleItems,
    IReadOnlyList<PromoterBlockedItemDto> BlockedItems,
    long TotalEligibleCentimes);

public sealed record PromoterBatchLineDto(
    string Id,
    string BatchId,
    string LineKind,
    string? AllocationEntryId,
    string? DepositId,
    string? SettlementChequeId,
    string SourceLedgerEntryId,
    string? ClientName,
    string OfficeFileId,
    string OfficeFileReference,
    string? ProjectReference,
    string? PropertyUnitReference,
    string SourceDate,
    string? AllocationDate,
    string SourceReference,
    string? FundingReference,
    string? FundingPartyName,
    long SourceAmountCentimes,
    long OriginalAllocatedAmountCentimes,
    long CorrectedAmountCentimes,
    long ReservedBeforeDraftCentimes,
    long AvailableAtDraftCentimes,
    long ProposedAmountCentimes,
    long? CorrectedAtApprovalCentimes,
    long? ReservedAtApprovalCentimes,
    long? AvailableAtApprovalCentimes,
    string Decision,
    string? ReviewReason);

public sealed record PromoterPaymentChequeEventDto(
    string Id,
    string ChequeId,
    int Sequence,
    string EventType,
    long OccurredAtUtcUnixMs,
    long RecordedAtUtcUnixMs,
    string? EvidenceReference,
    string? Notes,
    string? TreasuryLedgerEntryId);

public sealed record PromoterPaymentChequeDto(
    string Id,
    string BatchId,
    string TreasuryAccountId,
    string PayeePartyId,
    string PayeeName,
    string ChequeNumber,
    string ChequeDate,
    long AmountCentimes,
    long IssuedAtUtcUnixMs,
    string CurrentStatus,
    IReadOnlyList<PromoterPaymentChequeEventDto> Events);

public sealed record PromoterBatchDto(
    string Id,
    string PromoterPartyId,
    string PromoterName,
    string TreasuryAccountId,
    string PeriodStart,
    string PeriodEnd,
    string Status,
    long TotalAmountCentimes,
    long CreatedAtUtcUnixMs,
    long? ApprovedAtUtcUnixMs,
    IReadOnlyList<PromoterBatchLineDto> Lines,
    PromoterPaymentChequeDto? Cheque);

public sealed record PromoterReportSnapshotDto(
    string BatchId,
    string PromoterName,
    string TreasuryAccountName,
    string PeriodStart,
    string PeriodEnd,
    long ApprovedAtUtcUnixMs,
    string ChequeNumber,
    string ChequeDate,
    string ChequeStatus,
    long TotalAmountCentimes,
    int IncludedLineCount,
    IReadOnlyList<PromoterBatchLineDto> IncludedLines);

public sealed record OfficeFileDto(
    string Id,
    string Reference,
    string Title,
    string OpenedOn,
    string Status,
    long CreatedAtUtcUnixMs);

public sealed record CashMovementDto(
    string Id,
    string? OfficeFileId,
    string? OfficeFileReference,
    string Kind,
    string PaymentMethod,
    string FundPool,
    string SettlementStatus,
    string? SettlementNote,
    long? SettledAtUtcUnixMs,
    string? Reference,
    string? Notes,
    long AmountCentimes,
    string OccurredOn,
    long RecordedAtUtcUnixMs);

public sealed record OfficePartyDto(
    string Id,
    string? OfficeFileId,
    string? OfficeFileReference,
    string FullName,
    string Role,
    long CreatedAtUtcUnixMs);

public sealed record WorkspaceSnapshotDto(
    WorkspaceKpisDto Kpis,
    IReadOnlyList<TreasuryAccountDto> Accounts,
    IReadOnlyList<LedgerEntryDto> OpnLedgerEntries,
    IReadOnlyList<LedgerEntryDto> SdcLedgerEntries,
    IReadOnlyList<TreasuryStatementDto> Statements,
    IReadOnlyList<PartyDto> Parties,
    IReadOnlyList<PartyFileRoleDto> PartyFileRoles,
    IReadOnlyList<SdcSourceReceiptDto> SdcSourceReceipts,
    IReadOnlyList<SdcAllocationHoldDto> SdcAllocationHolds,
    IReadOnlyList<SdcClientLedgerEntryDto> SdcClientEntries,
    IReadOnlyList<ClientBalanceSummaryDto> ClientBalances,
    IReadOnlyList<IncomingLoanChequeDto> IncomingLoanCheques,
    IReadOnlyList<OfficeDepositDto> OfficeDeposits,
    IReadOnlyList<PromoterBatchDto> PromoterBatches,
    IReadOnlyList<OfficeFileDto> OfficeFiles,
    IReadOnlyList<CashMovementDto> CashMovements,
    IReadOnlyList<OfficePartyDto> OfficeParties,
    OfficeProfileDto OfficeProfile);

// --- Attachments (schema v20, SEC-06) ---
public sealed record AttachmentDto(
    string Id,
    string LinkedType,
    string LinkedId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    long CreatedAtUtcUnixMs);

public sealed record AttachmentListResponse(IReadOnlyList<AttachmentDto> Attachments);

public sealed record CreateAttachmentWebRequest(
    string LinkedType,
    string LinkedId,
    string FileName,
    string ContentType,
    string ContentBase64);

public sealed record AttachmentDeleteResponse(bool Deleted);
