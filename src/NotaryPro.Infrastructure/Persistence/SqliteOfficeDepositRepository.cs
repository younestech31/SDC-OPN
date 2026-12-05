using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteOfficeDepositRepository(
    SqliteOfficeDatabase database) : IOfficeDepositRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<Guid> GetAccountIdAsync(
        TreasuryAccountCode accountCode,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            if (accountCode is not (TreasuryAccountCode.OPN or TreasuryAccountCode.SDC))
                throw new InvalidOperationException("Deposits must be assigned to OPN or SDC.");

            var accountId = await context.TreasuryAccounts.AsNoTracking()
                .Where(item => item.Code == accountCode && item.IsActive)
                .Select(item => item.Id)
                .SingleOrDefaultAsync(token);
            return accountId == Guid.Empty
                ? throw new InvalidOperationException($"Treasury account '{accountCode}' is missing or inactive.")
                : accountId;
        }, cancellationToken);

    public Task AddAsync(OfficeDeposit deposit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deposit);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var accountCode = await context.TreasuryAccounts.AsNoTracking()
                .Where(item => item.Id == deposit.TreasuryAccountId && item.IsActive)
                .Select(item => (TreasuryAccountCode?)item.Code)
                .SingleOrDefaultAsync(token);
            if (accountCode is not (TreasuryAccountCode.OPN or TreasuryAccountCode.SDC))
                throw new InvalidOperationException("The deposit must belong to an active OPN or SDC account.");
            if (accountCode == TreasuryAccountCode.SDC && deposit.SourceLedgerEntryId is null)
                throw new InvalidOperationException("A new SDC deposit must be linked to an exact posted SDC receipt before registration.");

            if (!await context.OfficeFiles.AsNoTracking().AnyAsync(item => item.Id == deposit.OfficeFileId, token))
                throw new KeyNotFoundException($"Office file '{deposit.OfficeFileId}' does not exist.");
            if (!await context.Parties.AsNoTracking().AnyAsync(item => item.Id == deposit.DepositorPartyId, token))
                throw new KeyNotFoundException($"Depositor party '{deposit.DepositorPartyId}' does not exist.");
            if (!await context.Parties.AsNoTracking().AnyAsync(item => item.Id == deposit.RightsHolderPartyId, token))
                throw new KeyNotFoundException($"Rights-holder party '{deposit.RightsHolderPartyId}' does not exist.");
            if (deposit.BeneficiaryPartyId is Guid beneficiaryId
                && !await context.Parties.AsNoTracking().AnyAsync(item => item.Id == beneficiaryId, token))
                throw new KeyNotFoundException($"Beneficiary party '{beneficiaryId}' does not exist.");

            if (deposit.SourceLedgerEntryId is Guid sourceLedgerEntryId)
            {
                if (accountCode != TreasuryAccountCode.SDC)
                    throw new InvalidOperationException("Only SDC deposits can be linked to an SDC source receipt.");

                var sourceEntry = await context.LedgerEntries.AsNoTracking()
                    .SingleOrDefaultAsync(item => item.Id == sourceLedgerEntryId
                        && item.TreasuryAccountId == deposit.TreasuryAccountId, token);
                if (sourceEntry is null
                    || sourceEntry.Status != LedgerEntryStatus.Posted
                    || sourceEntry.Direction != LedgerDirection.Receipt
                    || sourceEntry.AmountCentimes != deposit.OriginalAmount.Centimes)
                    throw new InvalidOperationException("The deposit source must be a posted SDC receipt for the exact original deposit amount.");

                var alreadyLinked = await context.OfficeDeposits.AsNoTracking()
                    .AnyAsync(item => item.SourceLedgerEntryId == sourceLedgerEntryId, token);
                if (alreadyLinked)
                    throw new InvalidOperationException("This SDC receipt is already linked to another deposit.");

                var alreadyAllocated = await context.SdcClientLedgerEntries.AsNoTracking()
                    .AnyAsync(item => item.SourceLedgerEntryId == sourceLedgerEntryId
                        && item.EntryType == SdcClientLedgerEntryType.Allocation, token);
                if (alreadyAllocated)
                    throw new InvalidOperationException("This SDC receipt already has client allocations and cannot be linked as a deposit source.");

                var sourceHolds = await context.SdcAllocationHolds.AsNoTracking()
                    .Where(item => item.SourceLedgerEntryId == sourceLedgerEntryId)
                    .ToListAsync(token);
                if (sourceHolds.Count > 0)
                {
                    var holdIds = sourceHolds.Select(item => item.Id).ToArray();
                    var releasedTotal = await context.SdcAllocationHoldReleases.AsNoTracking()
                        .Where(item => holdIds.Contains(item.HoldId))
                        .Select(item => item.AmountCentimes)
                        .SumAsync(token);
                    var heldTotal = sourceHolds.Aggregate(
                        0L, (sum, item) => checked(sum + item.AmountCentimes));
                    if (heldTotal > releasedTotal)
                        throw new InvalidOperationException("An SDC receipt with an active allocation hold cannot be linked as a deposit source.");
                }
            }

            var duplicate = await context.OfficeDeposits.AsNoTracking()
                .AnyAsync(item => item.TreasuryAccountId == deposit.TreasuryAccountId
                    && item.Reference == deposit.Reference, token);
            if (duplicate)
                throw new InvalidOperationException("This deposit reference is already registered for the selected treasury account.");

            context.OfficeDeposits.Add(ToRecord(deposit));
            await EnsurePartyFileRoleAsync(
                context, deposit.DepositorPartyId, deposit.OfficeFileId,
                PartyFileRoleType.Depositor, deposit.CreatedAtUtc, token);
            await EnsurePartyFileRoleAsync(
                context, deposit.RightsHolderPartyId, deposit.OfficeFileId,
                PartyFileRoleType.RightsHolder, deposit.CreatedAtUtc, token);
            if (deposit.BeneficiaryPartyId is Guid beneficiaryPartyId)
                await EnsurePartyFileRoleAsync(
                    context, beneficiaryPartyId, deposit.OfficeFileId,
                    PartyFileRoleType.Beneficiary, deposit.CreatedAtUtc, token);

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<OfficeDeposit?> GetAsync(Guid depositId, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.OfficeDeposits.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .SingleOrDefaultAsync(item => item.Id == depositId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<OfficeDeposit>> ListAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<OfficeDeposit>>(async (context, token) =>
        {
            var records = await context.OfficeDeposits.AsNoTracking()
                .Include(item => item.TreasuryAccount)
                .OrderByDescending(item => item.OccurredOn)
                .ThenByDescending(item => item.CreatedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    private static async Task EnsurePartyFileRoleAsync(
        OfficeDbContext context,
        Guid partyId,
        Guid officeFileId,
        PartyFileRoleType role,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var exists = await context.PartyFileRoles.AnyAsync(item =>
            item.PartyId == partyId
            && item.OfficeFileId == officeFileId
            && item.Role == role, cancellationToken);
        if (exists)
            return;

        context.PartyFileRoles.Add(new PartyFileRoleRecord
        {
            Id = Guid.NewGuid(),
            PartyId = partyId,
            OfficeFileId = officeFileId,
            Role = role,
            CreatedAtUtcUnixMs = createdAtUtc.ToUnixTimeMilliseconds()
        });
    }

    private static OfficeDepositRecord ToRecord(OfficeDeposit deposit) => new()
    {
        Id = deposit.Id,
        TreasuryAccountId = deposit.TreasuryAccountId,
        OfficeFileId = deposit.OfficeFileId,
        DepositorPartyId = deposit.DepositorPartyId,
        RightsHolderPartyId = deposit.RightsHolderPartyId,
        BeneficiaryPartyId = deposit.BeneficiaryPartyId,
        SourceLedgerEntryId = deposit.SourceLedgerEntryId,
        OriginalAmountCentimes = deposit.OriginalAmount.Centimes,
        OccurredOn = deposit.OccurredOn,
        Reference = deposit.Reference,
        Notes = deposit.Notes,
        CreatedAtUtcUnixMs = deposit.CreatedAtUtc.ToUnixTimeMilliseconds(),
        Status = deposit.Status
    };

    private static OfficeDeposit FromRecord(OfficeDepositRecord record) =>
        OfficeDeposit.Rehydrate(
            record.Id,
            record.TreasuryAccountId,
            record.TreasuryAccount?.Code ?? throw new InvalidDataException("Deposit treasury account is missing."),
            record.OfficeFileId,
            record.DepositorPartyId,
            record.RightsHolderPartyId,
            record.BeneficiaryPartyId,
            Money.FromCentimes(record.OriginalAmountCentimes),
            record.OccurredOn,
            record.Reference,
            record.Notes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs),
            record.Status,
            record.SourceLedgerEntryId);
}
