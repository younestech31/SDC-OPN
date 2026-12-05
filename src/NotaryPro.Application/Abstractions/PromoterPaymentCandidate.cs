using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

/// <summary>
/// Read-only, pre-batch eligible amount. Candidate identity refers to the
/// allocation event, or to the prepared net-deposit cheque for DepositNet.
/// </summary>
public sealed record PromoterPaymentCandidate(
    Guid Id,
    PromoterPaymentCandidateSourceType SourceType,
    Guid PromoterPartyId,
    string PromoterName,
    Guid? ClientPartyId,
    string? ClientName,
    Guid OfficeFileId,
    string OfficeFileReference,
    string? ProjectReference,
    string? PropertyUnitReference,
    DateOnly SourceDate,
    DateOnly? AllocationDate,
    string SourceReference,
    string? FundingReference,
    string? FundingPartyName,
    Money SourceAmount,
    Money OriginalAllocatedAmount,
    Money CorrectedAmount,
    Money ReservedAmount,
    Money EligibleAmount,
    Guid? SourceLedgerEntryId,
    Guid? DepositId,
    Guid? SettlementChequeId);
