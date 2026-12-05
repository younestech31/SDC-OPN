using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

public sealed record SdcSourceAvailability(
    LedgerEntry Source,
    Money DistributedAmount,
    Money HeldAmount,
    Money AvailableAmount);
