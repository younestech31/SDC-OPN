using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// Immutable bank-loan cheque details. Approval, actual release, and the
/// received cheque value are deliberately separate amounts.
/// </summary>
public sealed class IncomingLoanCheque
{
    private IncomingLoanCheque(
        Guid id,
        Guid bankPartyId,
        string chequeNumber,
        DateOnly chequeDate,
        Money approvedLoanAmount,
        Money releasedLoanAmount,
        Money chequeAmount,
        Guid borrowerPartyId,
        Guid officeFileId,
        Guid? promoterPartyId,
        string loanReference,
        string? projectReference,
        string? propertyUnitReference,
        DateTimeOffset receivedAtUtc)
    {
        Id = id;
        BankPartyId = bankPartyId;
        ChequeNumber = chequeNumber;
        ChequeDate = chequeDate;
        ApprovedLoanAmount = approvedLoanAmount;
        ReleasedLoanAmount = releasedLoanAmount;
        ChequeAmount = chequeAmount;
        BorrowerPartyId = borrowerPartyId;
        OfficeFileId = officeFileId;
        PromoterPartyId = promoterPartyId;
        LoanReference = loanReference;
        ProjectReference = projectReference;
        PropertyUnitReference = propertyUnitReference;
        ReceivedAtUtc = receivedAtUtc;
    }

    public Guid Id { get; }
    public Guid BankPartyId { get; }
    public string ChequeNumber { get; }
    public DateOnly ChequeDate { get; }
    public Money ApprovedLoanAmount { get; }
    public Money ReleasedLoanAmount { get; }
    public Money ChequeAmount { get; }
    public Guid BorrowerPartyId { get; }
    public Guid OfficeFileId { get; }
    public Guid? PromoterPartyId { get; }
    public string LoanReference { get; }
    public string? ProjectReference { get; }
    public string? PropertyUnitReference { get; }
    public DateTimeOffset ReceivedAtUtc { get; }

    public static IncomingLoanCheque Create(
        Guid bankPartyId,
        string chequeNumber,
        DateOnly chequeDate,
        Money approvedLoanAmount,
        Money releasedLoanAmount,
        Money chequeAmount,
        Guid borrowerPartyId,
        Guid officeFileId,
        Guid? promoterPartyId,
        string loanReference,
        string? projectReference,
        string? propertyUnitReference,
        DateTimeOffset receivedAtUtc)
    {
        if (bankPartyId == Guid.Empty || borrowerPartyId == Guid.Empty || officeFileId == Guid.Empty
            || promoterPartyId == Guid.Empty)
            throw new ArgumentException("Valid bank, borrower, file, and optional promoter identifiers are required.");
        if (chequeDate == DateOnly.MinValue || receivedAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("Valid cheque and received dates are required.");
        if (approvedLoanAmount <= Money.Zero || releasedLoanAmount <= Money.Zero || chequeAmount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(chequeAmount), "Approved, released, and cheque amounts must be positive.");
        if (releasedLoanAmount > approvedLoanAmount)
            throw new InvalidOperationException("The released loan amount cannot exceed the approved loan amount.");
        if (chequeAmount > releasedLoanAmount)
            throw new InvalidOperationException("The received cheque amount cannot exceed the amount actually released by the bank.");

        var normalizedChequeNumber = NormalizeRequired(chequeNumber, nameof(chequeNumber), 40);
        var normalizedLoanReference = NormalizeRequired(loanReference, nameof(loanReference), 80);
        var normalizedProjectReference = NormalizeOptional(projectReference, nameof(projectReference), 80);
        var normalizedPropertyReference = NormalizeOptional(propertyUnitReference, nameof(propertyUnitReference), 80);

        return new IncomingLoanCheque(
            Guid.NewGuid(), bankPartyId, normalizedChequeNumber, chequeDate,
            approvedLoanAmount, releasedLoanAmount, chequeAmount,
            borrowerPartyId, officeFileId, promoterPartyId, normalizedLoanReference,
            normalizedProjectReference, normalizedPropertyReference, receivedAtUtc.ToUniversalTime());
    }

    public static IncomingLoanCheque Rehydrate(
        Guid id,
        Guid bankPartyId,
        string chequeNumber,
        DateOnly chequeDate,
        Money approvedLoanAmount,
        Money releasedLoanAmount,
        Money chequeAmount,
        Guid borrowerPartyId,
        Guid officeFileId,
        Guid? promoterPartyId,
        string loanReference,
        string? projectReference,
        string? propertyUnitReference,
        DateTimeOffset receivedAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid incoming cheque identifier is required.", nameof(id));
        var validated = Create(
            bankPartyId, chequeNumber, chequeDate, approvedLoanAmount,
            releasedLoanAmount, chequeAmount, borrowerPartyId, officeFileId,
            promoterPartyId, loanReference, projectReference, propertyUnitReference,
            receivedAtUtc);
        return new IncomingLoanCheque(
            id, validated.BankPartyId, validated.ChequeNumber, validated.ChequeDate,
            validated.ApprovedLoanAmount, validated.ReleasedLoanAmount, validated.ChequeAmount,
            validated.BorrowerPartyId, validated.OfficeFileId, validated.PromoterPartyId,
            validated.LoanReference, validated.ProjectReference, validated.PropertyUnitReference,
            validated.ReceivedAtUtc);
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
