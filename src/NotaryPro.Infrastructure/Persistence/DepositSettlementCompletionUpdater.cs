using Microsoft.EntityFrameworkCore;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// Marks a deposit settled only when every positive-value settlement cheque
/// has either an individual cleared event or a paid-through-promoter-batch
/// event. An aggregate batch disbursement is never copied to individual
/// cheque ledger links.
/// </summary>
internal static class DepositSettlementCompletionUpdater
{
    public static async Task UpdateIfCompletedAsync(
        OfficeDbContext context,
        Guid settlementId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var chequeIds = await context.DepositSettlementCheques.AsNoTracking()
            .Where(item => item.SettlementId == settlementId)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);

        if (chequeIds.Count == 0)
            return;

        foreach (var chequeId in chequeIds)
        {
            var latestIndividualEvent = await context.DepositSettlementChequeEvents.AsNoTracking()
                .Where(item => item.ChequeId == chequeId)
                .OrderByDescending(item => item.Sequence)
                .Select(item => (DepositSettlementChequeEventType?)item.EventType)
                .FirstOrDefaultAsync(cancellationToken);

            var paidThroughPromoterBatch = await context.DepositSettlementChequeBatchEvents.AsNoTracking()
                .AnyAsync(item => item.ChequeId == chequeId
                    && item.EventType == DepositSettlementChequeBatchEventType.PaidThroughPromoterBatch,
                    cancellationToken);

            if (latestIndividualEvent != DepositSettlementChequeEventType.Cleared
                && !paidThroughPromoterBatch)
                return;
        }

        var settlement = await context.DepositSettlements
            .SingleOrDefaultAsync(item => item.Id == settlementId, cancellationToken);
        if (settlement is null)
            throw new InvalidDataException("The completed settlement record is missing.");

        var deposit = await context.OfficeDeposits
            .SingleOrDefaultAsync(item => item.Id == settlement.DepositId, cancellationToken);
        if (deposit is null)
            throw new InvalidDataException("The completed settlement deposit is missing.");

        if (deposit.Status == OfficeDepositStatus.SettlementPrepared)
            deposit.Status = OfficeDepositStatus.Settled;
    }
}
