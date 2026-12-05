using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

/// <summary>
/// A traceable item that resembles a promoter entitlement but is deliberately
/// excluded from the eligible total until the missing proof/context is fixed.
/// </summary>
public sealed record PromoterPaymentBlockedItem(
    Guid Id,
    PromoterPaymentCandidateSourceType SourceType,
    DateOnly SourceDate,
    string SourceReference,
    Guid? OfficeFileId,
    string? OfficeFileReference,
    Money Amount,
    string Reason);
