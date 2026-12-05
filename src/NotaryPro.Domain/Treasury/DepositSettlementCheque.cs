using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Treasury;

/// <summary>
/// A positive-value cheque payable to one party and drawn on the same treasury
/// account that holds the original deposit. Lifecycle history is stored separately.
/// </summary>
public sealed class DepositSettlementCheque
{
    private DepositSettlementCheque(
        Guid id,
        Guid settlementId,
        Guid treasuryAccountId,
        Guid payeePartyId,
        DepositSettlementChequeType chequeType,
        Money amount,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        SettlementId = settlementId;
        TreasuryAccountId = treasuryAccountId;
        PayeePartyId = payeePartyId;
        ChequeType = chequeType;
        Amount = amount;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public Guid SettlementId { get; }
    public Guid TreasuryAccountId { get; }
    public Guid PayeePartyId { get; }
    public DepositSettlementChequeType ChequeType { get; }
    public Money Amount { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static DepositSettlementCheque Create(
        DepositSettlement settlement,
        OfficeDeposit deposit,
        Guid payeePartyId,
        DepositSettlementChequeType chequeType,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        ArgumentNullException.ThrowIfNull(deposit);
        if (settlement.DepositId != deposit.Id)
            throw new InvalidOperationException("The settlement and deposit do not match.");
        if (payeePartyId == Guid.Empty)
            throw new ArgumentException("A cheque payee is required.", nameof(payeePartyId));
        if (!Enum.IsDefined(chequeType))
            throw new ArgumentOutOfRangeException(nameof(chequeType));
        if (createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("A valid cheque creation timestamp is required.", nameof(createdAtUtc));

        var amount = chequeType switch
        {
            DepositSettlementChequeType.Tax => settlement.TaxAmount,
            DepositSettlementChequeType.Net => settlement.NetAmount,
            _ => throw new ArgumentOutOfRangeException(nameof(chequeType))
        };
        if (amount <= Money.Zero)
            throw new InvalidOperationException("A zero-value cheque must never be created.");

        if (chequeType == DepositSettlementChequeType.Net
            && payeePartyId != deposit.RightsHolderPartyId)
            throw new InvalidOperationException("The net cheque must be payable to the deposit rights-holder.");

        return new DepositSettlementCheque(
            Guid.NewGuid(), settlement.Id, deposit.TreasuryAccountId,
            payeePartyId, chequeType, amount, createdAtUtc.ToUniversalTime());
    }

    public static DepositSettlementCheque Rehydrate(
        Guid id,
        Guid settlementId,
        Guid treasuryAccountId,
        Guid payeePartyId,
        DepositSettlementChequeType chequeType,
        Money amount,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty || settlementId == Guid.Empty || treasuryAccountId == Guid.Empty || payeePartyId == Guid.Empty)
            throw new ArgumentException("Valid cheque, settlement, account, and payee identifiers are required.");
        if (!Enum.IsDefined(chequeType) || amount <= Money.Zero || createdAtUtc == DateTimeOffset.MinValue)
            throw new ArgumentException("The cheque type, amount, or creation timestamp is invalid.");

        return new DepositSettlementCheque(
            id, settlementId, treasuryAccountId, payeePartyId,
            chequeType, amount, createdAtUtc.ToUniversalTime());
    }
}
