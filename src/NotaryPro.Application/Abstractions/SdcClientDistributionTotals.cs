using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Abstractions;

public sealed record SdcClientDistributionTotals(
    Money PostedReceipts,
    Money DistributedReceipts,
    Money UnallocatedReceipts,
    Money HeldReceipts,
    Money AvailableUnallocatedReceipts,
    Money PostedDisbursements,
    Money DistributedDisbursements,
    Money UnallocatedDisbursements,
    Money TotalClientBalances);
