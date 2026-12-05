using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// One immutable settlement of a verified deposit. The tax portion is copied
/// from the tax document; the net amount is derived by subtraction only.
/// </summary>
public sealed class DepositSettlement
{
    private DepositSettlement(
        Guid id,
        Guid depositId,
        Guid taxVerificationId,
        Money originalAmount,
        Money taxAmount,
        Money netAmount,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        DepositId = depositId;
        TaxVerificationId = taxVerificationId;
        OriginalAmount = originalAmount;
        TaxAmount = taxAmount;
        NetAmount = netAmount;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public Guid DepositId { get; }
    public Guid TaxVerificationId { get; }
    public Money OriginalAmount { get; }
    public Money TaxAmount { get; }
    public Money NetAmount { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static DepositSettlement Create(
        OfficeDeposit deposit,
        TaxVerification verification,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(deposit);
        ArgumentNullException.ThrowIfNull(verification);
        if (deposit.Status != OfficeDepositStatus.TaxVerified)
            throw new InvalidOperationException("Only a tax-verified deposit can be settled.");
        if (verification.DepositId != deposit.Id)
            throw new InvalidOperationException("The tax verification belongs to another deposit.");
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid settlement timestamp is required.", nameof(createdAtUtc));

        var taxAmount = verification.DocumentedDebtAmount;
        if (taxAmount < Money.Zero || taxAmount > deposit.OriginalAmount)
            throw new InvalidOperationException("The documented tax debt cannot exceed the original deposit amount.");

        var netAmount = deposit.OriginalAmount - taxAmount;
        if (checked(taxAmount.Centimes + netAmount.Centimes) != deposit.OriginalAmount.Centimes)
            throw new InvalidOperationException("The deposit settlement amounts do not reconcile exactly.");

        return new DepositSettlement(
            Guid.NewGuid(), deposit.Id, verification.Id,
            deposit.OriginalAmount, taxAmount, netAmount, createdAtUtc.ToUniversalTime());
    }

    public static DepositSettlement Rehydrate(
        Guid id,
        Guid depositId,
        Guid taxVerificationId,
        Money originalAmount,
        Money taxAmount,
        Money netAmount,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty || depositId == Guid.Empty || taxVerificationId == Guid.Empty)
            throw new ArgumentException("Valid settlement, deposit, and tax verification identifiers are required.");
        if (originalAmount <= Money.Zero || taxAmount < Money.Zero || netAmount < Money.Zero)
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "Settlement amounts are outside the valid range.");
        if (checked(taxAmount.Centimes + netAmount.Centimes) != originalAmount.Centimes)
            throw new ArgumentException("The original deposit must equal the tax and net amounts.");
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid settlement timestamp is required.", nameof(createdAtUtc));

        return new DepositSettlement(
            id, depositId, taxVerificationId, originalAmount,
            taxAmount, netAmount, createdAtUtc.ToUniversalTime());
    }
}
