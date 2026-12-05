namespace NotaryPro.Domain.Treasury;

public enum IncomingLoanChequeEventType
{
    Received,
    Deposited,
    PendingCollection,
    Collected,
    Returned,
    Rejected,
    Cancelled
}
