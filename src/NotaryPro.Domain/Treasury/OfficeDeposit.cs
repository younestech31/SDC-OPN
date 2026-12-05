using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A deposit file held for tax verification. This record does not itself
/// create a treasury receipt or increase an OPN/SDC ledger balance.
/// </summary>
public sealed class OfficeDeposit
{
    private OfficeDeposit(
        Guid id,
        Guid treasuryAccountId,
        TreasuryAccountCode accountCode,
        Guid officeFileId,
        Guid depositorPartyId,
        Guid rightsHolderPartyId,
        Guid? beneficiaryPartyId,
        Money originalAmount,
        DateOnly occurredOn,
        string reference,
        string? notes,
        DateTimeOffset createdAtUtc,
        OfficeDepositStatus status,
        Guid? sourceLedgerEntryId)
    {
        Id = id;
        TreasuryAccountId = treasuryAccountId;
        AccountCode = accountCode;
        OfficeFileId = officeFileId;
        DepositorPartyId = depositorPartyId;
        RightsHolderPartyId = rightsHolderPartyId;
        BeneficiaryPartyId = beneficiaryPartyId;
        OriginalAmount = originalAmount;
        OccurredOn = occurredOn;
        Reference = reference;
        Notes = notes;
        CreatedAtUtc = createdAtUtc;
        Status = status;
        SourceLedgerEntryId = sourceLedgerEntryId;
    }

    public Guid Id { get; }
    public Guid TreasuryAccountId { get; }
    public TreasuryAccountCode AccountCode { get; }
    public Guid OfficeFileId { get; }
    public Guid DepositorPartyId { get; }
    public Guid RightsHolderPartyId { get; }
    public Guid? BeneficiaryPartyId { get; }
    public Money OriginalAmount { get; }
    public DateOnly OccurredOn { get; }
    public string Reference { get; }
    public string? Notes { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public OfficeDepositStatus Status { get; }
    public Guid? SourceLedgerEntryId { get; }

    public static OfficeDeposit Create(
        Guid treasuryAccountId,
        TreasuryAccountCode accountCode,
        Guid officeFileId,
        Guid depositorPartyId,
        Guid rightsHolderPartyId,
        Guid? beneficiaryPartyId,
        Money originalAmount,
        DateOnly occurredOn,
        string reference,
        string? notes,
        DateTimeOffset createdAtUtc,
        Guid? sourceLedgerEntryId = null)
    {
        if (treasuryAccountId == Guid.Empty || accountCode is not (TreasuryAccountCode.OPN or TreasuryAccountCode.SDC) || officeFileId == Guid.Empty
            || depositorPartyId == Guid.Empty || rightsHolderPartyId == Guid.Empty
            || beneficiaryPartyId == Guid.Empty || sourceLedgerEntryId == Guid.Empty)
            throw new ArgumentException("Valid account, file, depositor, rights-holder, and optional beneficiary identifiers are required.");
        if (originalAmount <= Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "The original deposit amount must be positive.");
        if (occurredOn == DateOnly.MinValue || createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid deposit date and creation timestamp are required.");

        if (sourceLedgerEntryId is not null && accountCode != TreasuryAccountCode.SDC)
            throw new InvalidOperationException("Only an SDC deposit may be linked to a source receipt for promoter eligibility.");

        var normalizedReference = NormalizeRequired(reference, nameof(reference), 120);
        var normalizedNotes = NormalizeOptional(notes, nameof(notes), 500);

        return new OfficeDeposit(
            Guid.NewGuid(), treasuryAccountId, accountCode, officeFileId,
            depositorPartyId, rightsHolderPartyId, beneficiaryPartyId,
            originalAmount, occurredOn, normalizedReference, normalizedNotes,
            createdAtUtc.ToUniversalTime(), OfficeDepositStatus.PendingTaxVerification, sourceLedgerEntryId);
    }

    public static OfficeDeposit Rehydrate(
        Guid id,
        Guid treasuryAccountId,
        TreasuryAccountCode accountCode,
        Guid officeFileId,
        Guid depositorPartyId,
        Guid rightsHolderPartyId,
        Guid? beneficiaryPartyId,
        Money originalAmount,
        DateOnly occurredOn,
        string reference,
        string? notes,
        DateTimeOffset createdAtUtc,
        OfficeDepositStatus status,
        Guid? sourceLedgerEntryId = null)
    {
        if (id == Guid.Empty || !Enum.IsDefined(status))
            throw new ArgumentException("A valid deposit identifier and status are required.");
        var validated = Create(
            treasuryAccountId, accountCode, officeFileId, depositorPartyId, rightsHolderPartyId,
            beneficiaryPartyId, originalAmount, occurredOn, reference, notes, createdAtUtc, sourceLedgerEntryId);
        return new OfficeDeposit(
            id, validated.TreasuryAccountId, validated.AccountCode, validated.OfficeFileId,
            validated.DepositorPartyId, validated.RightsHolderPartyId,
            validated.BeneficiaryPartyId, validated.OriginalAmount,
            validated.OccurredOn, validated.Reference, validated.Notes,
            validated.CreatedAtUtc, status, validated.SourceLedgerEntryId);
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
