namespace NotaryPro.Domain.Treasury;

public enum DepositSettlementChequeStatus
{
    Draft,
    Issued,
    Delivered,
    Cleared,
    Returned,
    Rejected,
    Cancelled,
    ConsolidatedIntoPromoterBatch,
    PaidThroughPromoterBatch
}
