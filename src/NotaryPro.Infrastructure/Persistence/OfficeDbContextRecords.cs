using System;
using System.Collections.Generic;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

public enum PromoterPaymentBatchLineEventType
{
    Created,
    Updated,
    Approved,
    Cancelled,
    Modified,
    Reviewed
}

public sealed class OfficeFileRecord
{
    public Guid Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public OfficeFileStatus Status { get; set; } = OfficeFileStatus.Open;
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<CashMovementRecord> Movements { get; set; } = new List<CashMovementRecord>();
    public ICollection<OfficePartyRecord> Parties { get; set; } = new List<OfficePartyRecord>();
}

public sealed class CashMovementRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public MovementKind Kind { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public FundPool FundPool { get; set; }
    public MovementSettlementStatus SettlementStatus { get; set; }
    public string? SettlementNote { get; set; }
    public long? SettledAtUtcUnixMs { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class OfficePartyRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public string FullName { get; set; } = string.Empty;
    public OfficePartyRole Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class PartyRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public PartyType PartyType { get; set; }
    public string? NationalId { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class PartyFileRoleRecord
{
    public Guid Id { get; set; }
    public Guid PartyId { get; set; }
    public Guid OfficeFileId { get; set; }
    public PartyFileRoleType Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class TreasuryAccountRecord
{
    public Guid Id { get; set; }
    public TreasuryAccountCode Code { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public ICollection<TreasuryStatementRecord> Statements { get; set; } = new List<TreasuryStatementRecord>();
    public ICollection<LedgerEntryRecord> LedgerEntries { get; set; } = new List<LedgerEntryRecord>();
}

public sealed class LedgerEntryRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public LedgerEntryStatus Status { get; set; }
    public string? Reference { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public long? PostedAtUtcUnixMs { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public ICollection<TreasuryStatementLineRecord> StatementLines { get; set; } = new List<TreasuryStatementLineRecord>();
}

public sealed class TreasuryStatementRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long OpeningBalanceCentimes { get; set; }
    public long ClosingBalanceCentimes { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public ICollection<TreasuryStatementLineRecord> Lines { get; set; } = new List<TreasuryStatementLineRecord>();
}

public sealed class TreasuryStatementLineRecord
{
    public Guid Id { get; set; }
    public Guid StatementId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryStatementRecord? Statement { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string? Reference { get; set; }
    public string? Description { get; set; }
    public Guid? MatchedLedgerEntryId { get; set; }
    public LedgerEntryRecord? MatchedLedgerEntry { get; set; }
}

public sealed class SdcClientLedgerEntryRecord
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public Guid AccountId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid PartyId { get; set; }
    public Guid? SourceLedgerEntryId { get; set; }
    public Guid? ReversesEntryId { get; set; }
    public long AmountCentimes { get; set; }
    public LedgerDirection Direction { get; set; }
    public SdcClientLedgerEntryType EntryType { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public string Status { get; set; } = "Posted";
    public SdcClientLedgerContextRecord? Context { get; set; }
}

public sealed class SdcClientLedgerContextRecord
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public Guid LedgerEntryId { get; set; }
    public Guid? OfficeFileId { get; set; }
    public Guid? PromoterPartyId { get; set; }
    public Guid? RightsHolderPartyId { get; set; }
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
    public long TotalAdvancedCentimes { get; set; }
    public long TotalAllocatedCentimes { get; set; }
    public long TotalReleasedCentimes { get; set; }
    public long BalanceCentimes { get; set; }
    public long UpdatedAtUtcUnixMs { get; set; }
}

public sealed class SdcAllocationHoldRecord
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid? SourceLedgerEntryId { get; set; }
    public long AmountCentimes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ReleasedAtUtcUnixMs { get; set; }
    public ICollection<SdcAllocationHoldReleaseRecord> Releases { get; set; } = new List<SdcAllocationHoldReleaseRecord>();
}

public sealed class SdcAllocationHoldReleaseRecord
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public long AmountCentimes { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public long ReleasedAtUtcUnixMs { get; set; }
}

public sealed class IncomingLoanChequeRecord
{
    public Guid Id { get; set; }
    public Guid BankPartyId { get; set; }
    public PartyRecord? BankParty { get; set; }
    public Guid BorrowerPartyId { get; set; }
    public Guid OfficeFileId { get; set; }
    public Guid? PromoterPartyId { get; set; }
    public string CheckNumber { get; set; } = string.Empty;
    public string ChequeNumber { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public long AmountCentimes { get; set; }
    public long ChequeAmountCentimes { get; set; }
    public long ApprovedLoanAmountCentimes { get; set; }
    public long ReleasedLoanAmountCentimes { get; set; }
    public string DrawerName { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public DateOnly ChequeDate { get; set; }
    public string LoanReference { get; set; } = string.Empty;
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
    public IncomingLoanChequeStatus Status { get; set; }
    public long ReceivedAtUtcUnixMs { get; set; }
    public string? Notes { get; set; }
    public ICollection<IncomingLoanChequeEventRecord> Events { get; set; } = new List<IncomingLoanChequeEventRecord>();
}

public sealed class IncomingLoanChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid CheckId { get; set; }
    public Guid ChequeId { get; set; }
    public IncomingLoanChequeRecord? Check { get; set; }
    public IncomingLoanChequeEventType EventType { get; set; }
    public int Sequence { get; set; }
    public string? Detail { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public Guid? SdcLedgerEntryId { get; set; }
    public Guid? TreasuryAccountId { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class OfficeDepositRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public Guid DepositorPartyId { get; set; }
    public Guid RightsHolderPartyId { get; set; }
    public Guid? BeneficiaryPartyId { get; set; }
    public Guid? SourceLedgerEntryId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public long AmountCentimes { get; set; }
    public long OriginalAmountCentimes { get; set; }
    public DateOnly DepositedOn { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string BankName { get; set; } = string.Empty;
    public string? ReceiptReference { get; set; }
    public string? Notes { get; set; }
    public OfficeDepositStatus Status { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public TaxVerificationRecord? TaxVerification { get; set; }
    public DepositSettlementRecord? Settlement { get; set; }
}

public sealed class TaxVerificationRecord
{
    public Guid Id { get; set; }
    public Guid DepositId { get; set; }
    public Guid TaxOfficePartyId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string? DocumentReference { get; set; }
    public DateOnly DocumentDate { get; set; }
    public long VerifiedAmountCentimes { get; set; }
    public long DocumentedDebtAmountCentimes { get; set; }
    public DateOnly VerifiedOn { get; set; }
    public string Status { get; set; } = "Verified";
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public long VerifiedAtUtcUnixMs { get; set; }
}

public sealed class DepositSettlementRecord
{
    public Guid Id { get; set; }
    public Guid DepositId { get; set; }
    public Guid TaxVerificationId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public long TotalCentimes { get; set; }
    public long OriginalAmountCentimes { get; set; }
    public long TaxAmountCentimes { get; set; }
    public long NetAmountCentimes { get; set; }
    public DateOnly SettledOn { get; set; }
    public string Status { get; set; } = "Settled";
    public string? Notes { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<DepositSettlementChequeRecord> Cheques { get; set; } = new List<DepositSettlementChequeRecord>();
}

public sealed class DepositSettlementChequeRecord
{
    public Guid Id { get; set; }
    public Guid SettlementId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid PayeePartyId { get; set; }
    public DepositSettlementRecord? Settlement { get; set; }
    public string BankName { get; set; } = string.Empty;
    public string CheckNumber { get; set; } = string.Empty;
    public string ChequeNumber { get; set; } = string.Empty;
    public DepositSettlementChequeType ChequeType { get; set; }
    public long AmountCentimes { get; set; }
    public DepositSettlementChequeStatus Status { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<DepositSettlementChequeEventRecord> Events { get; set; } = new List<DepositSettlementChequeEventRecord>();
    public ICollection<DepositSettlementChequeBatchEventRecord> BatchEvents { get; set; } = new List<DepositSettlementChequeBatchEventRecord>();
}

public sealed class DepositSettlementChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid? TreasuryLedgerEntryId { get; set; }
    public DepositSettlementChequeRecord? Cheque { get; set; }
    public DepositSettlementChequeEventType EventType { get; set; }
    public int Sequence { get; set; }
    public string? Detail { get; set; }
    public string? ChequeNumber { get; set; }
    public DateOnly? ChequeDate { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class PromoterPaymentBatchRecord
{
    public Guid Id { get; set; }
    public Guid PromoterPartyId { get; set; }
    public PartyRecord? PromoterParty { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public PromoterPaymentBatchStatus Status { get; set; } = PromoterPaymentBatchStatus.Draft;
    public long TotalAmountCentimes { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ApprovedAtUtcUnixMs { get; set; }
    public ICollection<PromoterPaymentBatchLineRecord> Lines { get; set; } = new List<PromoterPaymentBatchLineRecord>();
    public ICollection<PromoterPaymentBatchDepositNetLineRecord> DepositNetLines { get; set; } = new List<PromoterPaymentBatchDepositNetLineRecord>();
    public ICollection<PromoterPaymentBatchLineEventRecord> Events { get; set; } = new List<PromoterPaymentBatchLineEventRecord>();
}

public sealed class PromoterPaymentBatchLineRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid PromoterId { get; set; }
    public Guid AllocationEntryId { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public PromoterPaymentCandidateSourceType SourceType { get; set; }
    public Guid ClientPartyId { get; set; }
    public Guid OfficeFileId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string OfficeFileReference { get; set; } = string.Empty;
    public string? ProjectReference { get; set; }
    public string? PropertyUnitReference { get; set; }
    public DateOnly SourceDate { get; set; }
    public DateOnly AllocationDate { get; set; }
    public string SourceReference { get; set; } = string.Empty;
    public string? FundingReference { get; set; }
    public string? FundingPartyName { get; set; }
    public long SourceAmountCentimes { get; set; }
    public long OriginalAllocatedAmountCentimes { get; set; }
    public long CorrectedAmountCentimes { get; set; }
    public long? CorrectedAtApprovalCentimes { get; set; }
    public long ReservedBeforeDraftCentimes { get; set; }
    public long AvailableAtDraftCentimes { get; set; }
    public long? ReservedAtApprovalCentimes { get; set; }
    public long? AvailableAtApprovalCentimes { get; set; }
    public long ProposedAmountCentimes { get; set; }
    public long AmountCentimes { get; set; }
    public PromoterPaymentBatchLineDecision Decision { get; set; } = PromoterPaymentBatchLineDecision.Included;
    public string Status { get; set; } = "Pending";
    public string? Notes { get; set; }
    public string? ReviewReason { get; set; }
    public ICollection<PromoterPaymentBatchLineEventRecord> Events { get; set; } = new List<PromoterPaymentBatchLineEventRecord>();
}

public sealed class PromoterPaymentBatchLineEventRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid LineId { get; set; }
    public PromoterPaymentBatchLineRecord? Line { get; set; }
    public string EventType { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public PromoterPaymentBatchLineDecision? PreviousDecision { get; set; }
    public PromoterPaymentBatchLineDecision NewDecision { get; set; }
    public long PreviousAmountCentimes { get; set; }
    public long NewAmountCentimes { get; set; }
    public string? Reason { get; set; }
    public string? Detail { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class PromoterPaymentBatchDepositNetLineRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public PromoterPaymentBatchRecord? Batch { get; set; }
    public Guid DepositId { get; set; }
    public Guid SettlementChequeId { get; set; }
    public Guid SourceLedgerEntryId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public DateOnly SourceDate { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string SourceReference { get; set; } = string.Empty;
    public string? FundingReference { get; set; }
    public string? FundingPartyName { get; set; }
    public long SourceAmountCentimes { get; set; }
    public long TaxAmountCentimes { get; set; }
    public long NetAmountCentimes { get; set; }
    public long AvailableAtDraftCentimes { get; set; }
    public long? ReservedAtApprovalCentimes { get; set; }
    public long? AvailableAtApprovalCentimes { get; set; }
    public long ProposedAmountCentimes { get; set; }
    public PromoterPaymentBatchLineDecision Decision { get; set; } = PromoterPaymentBatchLineDecision.Included;
    public string Status { get; set; } = "Pending";
    public string? ReviewReason { get; set; }
    public ICollection<PromoterPaymentBatchDepositNetLineEventRecord> Events { get; set; } = new List<PromoterPaymentBatchDepositNetLineEventRecord>();
}

public sealed class PromoterPaymentBatchDepositNetLineEventRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid LineId { get; set; }
    public PromoterPaymentBatchDepositNetLineRecord? Line { get; set; }
    public string EventType { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public PromoterPaymentBatchLineDecision? PreviousDecision { get; set; }
    public PromoterPaymentBatchLineDecision NewDecision { get; set; }
    public long PreviousAmountCentimes { get; set; }
    public long NewAmountCentimes { get; set; }
    public string? Reason { get; set; }
    public string? Detail { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class DepositSettlementChequeBatchEventRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid ChequeId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid? PromoterPaymentBatchId { get; set; }
    public Guid? PromoterPaymentBatchLineId { get; set; }
    public Guid? PromoterPaymentChequeId { get; set; }
    public DepositSettlementChequeBatchEventType EventType { get; set; }
    public int Sequence { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Detail { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
}

public sealed class PromoterPaymentChequeRecord
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public Guid PromoterId { get; set; }
    public Guid PayeePartyId { get; set; }
    public PartyRecord? PayeeParty { get; set; }
    public string CheckNumber { get; set; } = string.Empty;
    public string ChequeNumber { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public long AmountCentimes { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly ChequeDate { get; set; }
    public PromoterPaymentChequeStatus Status { get; set; }
    public string? Notes { get; set; }
    public long IssuedAtUtcUnixMs { get; set; }
    public ICollection<PromoterPaymentChequeEventRecord> Events { get; set; } = new List<PromoterPaymentChequeEventRecord>();
}

public sealed class PromoterPaymentChequeEventRecord
{
    public Guid Id { get; set; }
    public Guid ChequeId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid? TreasuryLedgerEntryId { get; set; }
    public PromoterPaymentChequeRecord? Cheque { get; set; }
    public PromoterPaymentChequeEventType EventType { get; set; }
    public int Sequence { get; set; }
    public string? Detail { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
}

public sealed class OfficeProfileRecord
{
    public static readonly Guid SingletonId = new("11111111-1111-1111-1111-111111111111");

    public Guid Id { get; set; } = SingletonId;
    public string Wilaya { get; set; } = string.Empty;
    public string OfficeName { get; set; } = string.Empty;
    public string LicenseNumber { get; set; } = string.Empty;
    public string NotaryName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string TaxId { get; set; } = string.Empty;
    public long UpdatedAtUtcUnixMs { get; set; }
}

public sealed class AuditLogRecord
{
    public Guid Id { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string Details { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public string Outcome { get; set; } = "Success";
    public int? HttpStatus { get; set; } = 200;
    public long TimestampUtcUnixMs { get; set; }
    public long OccurredAtUtcUnixMs { get; set; }
}

public sealed class NotificationRecord
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Severity { get; set; } = "Info";
    public string Kind { get; set; } = "Info";
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string DedupeKey { get; set; } = string.Empty;
    public string? DueOn { get; set; }
    public bool IsRead { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public long? ReadAtUtcUnixMs { get; set; }
}

public sealed class DocumentTemplateRecord
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string PaperSize { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public string BodyHtml { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public long CreatedAtUtcUnixMs { get; set; }
    public long UpdatedAtUtcUnixMs { get; set; }
}

public sealed class AttachmentRecord
{
    public Guid Id { get; set; }
    public string OwnerType { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string LinkedType { get; set; } = string.Empty;
    public string LinkedId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public long CreatedAtUtcUnixMs { get; set; }
}
