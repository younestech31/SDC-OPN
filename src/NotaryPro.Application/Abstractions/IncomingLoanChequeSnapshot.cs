using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Abstractions;

public sealed record IncomingLoanChequeSnapshot(
    IncomingLoanCheque Cheque,
    IncomingLoanChequeStatus Status,
    IReadOnlyList<IncomingLoanChequeEvent> Events);
