namespace NotaryPro.Application.Abstractions;

public sealed record PromoterPaymentChequeSnapshot(
    Guid Id,
    Guid BatchId,
    Guid TreasuryAccountId,
    string TreasuryAccountCode,
    Guid PayeePartyId,
    string PayeeName,
    string ChequeNumber,
    DateOnly ChequeDate,
    long AmountCentimes,
    DateTimeOffset IssuedAtUtc);
