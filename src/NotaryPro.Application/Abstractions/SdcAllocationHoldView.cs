using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

public sealed record SdcAllocationHoldView(
    SdcAllocationHold Hold,
    Money ReleasedAmount,
    Money RemainingAmount);
