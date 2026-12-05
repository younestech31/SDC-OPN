using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed record SdcClientLedgerLine(
    SdcClientLedgerEntry Entry,
    Money RunningBalance);
