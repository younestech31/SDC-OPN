using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Records the tax debt exactly as stated in the supporting document.
/// No tax rate, liability, or amount is calculated by the application.
/// </summary>
public sealed class TaxVerification
{
    private TaxVerification(
        Guid id,
        Guid depositId,
        string documentReference,
        DateOnly documentDate,
        Guid taxOfficePartyId,
        Money documentedDebtAmount,
        string? notes,
        DateTimeOffset verifiedAtUtc)
    {
        Id = id;
        DepositId = depositId;
        DocumentReference = documentReference;
        DocumentDate = documentDate;
        TaxOfficePartyId = taxOfficePartyId;
        DocumentedDebtAmount = documentedDebtAmount;
        Notes = notes;
        VerifiedAtUtc = verifiedAtUtc;
    }

    public Guid Id { get; }
    public Guid DepositId { get; }
    public string DocumentReference { get; }
    public DateOnly DocumentDate { get; }
    public Guid TaxOfficePartyId { get; }
    public Money DocumentedDebtAmount { get; }
    public string? Notes { get; }
    public DateTimeOffset VerifiedAtUtc { get; }

    public static TaxVerification Create(
        Guid depositId,
        string documentReference,
        DateOnly documentDate,
        Guid taxOfficePartyId,
        Money documentedDebtAmount,
        string? notes,
        DateTimeOffset verifiedAtUtc)
    {
        if (depositId == Guid.Empty || taxOfficePartyId == Guid.Empty)
            throw new ArgumentException("Valid deposit and tax-office party identifiers are required.");
        if (documentDate == DateOnly.MinValue || verifiedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid tax document date and verification timestamp are required.");
        if (documentedDebtAmount < Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(documentedDebtAmount), "The documented tax debt cannot be negative.");

        var normalizedReference = NormalizeRequired(documentReference, nameof(documentReference), 120);
        var normalizedNotes = NormalizeOptional(notes, nameof(notes), 500);

        return new TaxVerification(
            Guid.NewGuid(), depositId, normalizedReference, documentDate,
            taxOfficePartyId, documentedDebtAmount, normalizedNotes,
            verifiedAtUtc.ToUniversalTime());
    }

    public static TaxVerification Rehydrate(
        Guid id,
        Guid depositId,
        string documentReference,
        DateOnly documentDate,
        Guid taxOfficePartyId,
        Money documentedDebtAmount,
        string? notes,
        DateTimeOffset verifiedAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid tax verification identifier is required.", nameof(id));
        var validated = Create(
            depositId, documentReference, documentDate, taxOfficePartyId,
            documentedDebtAmount, notes, verifiedAtUtc);
        return new TaxVerification(
            id, validated.DepositId, validated.DocumentReference, validated.DocumentDate,
            validated.TaxOfficePartyId, validated.DocumentedDebtAmount,
            validated.Notes, validated.VerifiedAtUtc);
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"A non-empty value of at most {maxLength} characters is required.", parameterName);
        return normalized;
    }

    private static string? NormalizeOptional(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
            return null;
        if (normalized.Length > maxLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"Maximum length is {maxLength} characters and control characters are not allowed.", parameterName);
        return normalized;
    }
}
