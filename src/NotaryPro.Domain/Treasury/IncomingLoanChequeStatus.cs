namespace NotaryPro.Domain.Treasury;

public enum IncomingLoanChequeStatus
{
    Received,
    Deposited,
    PendingCollection,
    Collected,
    Returned,
    Rejected,
    Cancelled
}
