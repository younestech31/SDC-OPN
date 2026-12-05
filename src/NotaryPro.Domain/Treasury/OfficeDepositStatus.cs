namespace NotaryPro.Domain.Treasury;

public enum OfficeDepositStatus
{
    PendingTaxVerification,
    TaxVerified,
    SettlementPrepared,
    Settled,
    Cancelled
}
