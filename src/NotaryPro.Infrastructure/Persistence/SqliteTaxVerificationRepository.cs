using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteTaxVerificationRepository(
    SqliteOfficeDatabase database) : ITaxVerificationRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(TaxVerification verification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(verification);
        return _database.WithContextAsync(async (context, token) =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(token);

            var deposit = await context.OfficeDeposits
                .SingleOrDefaultAsync(item => item.Id == verification.DepositId, token);
            if (deposit is null)
                throw new KeyNotFoundException($"Deposit '{verification.DepositId}' does not exist.");
            if (deposit.Status != OfficeDepositStatus.PendingTaxVerification)
                throw new InvalidOperationException("The deposit is not pending tax verification.");

            if (!await context.Parties.AsNoTracking()
                .AnyAsync(item => item.Id == verification.TaxOfficePartyId, token))
                throw new KeyNotFoundException($"Tax-office party '{verification.TaxOfficePartyId}' does not exist.");

            var duplicate = await context.TaxVerifications.AsNoTracking()
                .AnyAsync(item => item.DepositId == verification.DepositId, token);
            if (duplicate)
                throw new InvalidOperationException("A tax verification document is already registered for this deposit.");

            context.TaxVerifications.Add(ToRecord(verification));
            deposit.Status = OfficeDepositStatus.TaxVerified;

            var hasRole = await context.PartyFileRoles.AnyAsync(item =>
                item.PartyId == verification.TaxOfficePartyId
                && item.OfficeFileId == deposit.OfficeFileId
                && item.Role == PartyFileRoleType.TaxCollector, token);
            if (!hasRole)
            {
                context.PartyFileRoles.Add(new PartyFileRoleRecord
                {
                    Id = Guid.NewGuid(),
                    PartyId = verification.TaxOfficePartyId,
                    OfficeFileId = deposit.OfficeFileId,
                    Role = PartyFileRoleType.TaxCollector,
                    CreatedAtUtcUnixMs = verification.VerifiedAtUtc.ToUnixTimeMilliseconds()
                });
            }

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }

    public Task<TaxVerification?> GetByDepositIdAsync(
        Guid depositId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.TaxVerifications.AsNoTracking()
                .SingleOrDefaultAsync(item => item.DepositId == depositId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<TaxVerification>> ListAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<TaxVerification>>(async (context, token) =>
        {
            var records = await context.TaxVerifications.AsNoTracking()
                .OrderByDescending(item => item.VerifiedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    private static TaxVerificationRecord ToRecord(TaxVerification verification) => new()
    {
        Id = verification.Id,
        DepositId = verification.DepositId,
        DocumentReference = verification.DocumentReference,
        DocumentDate = verification.DocumentDate,
        TaxOfficePartyId = verification.TaxOfficePartyId,
        DocumentedDebtAmountCentimes = verification.DocumentedDebtAmount.Centimes,
        Notes = verification.Notes,
        VerifiedAtUtcUnixMs = verification.VerifiedAtUtc.ToUnixTimeMilliseconds()
    };

    private static TaxVerification FromRecord(TaxVerificationRecord record) =>
        TaxVerification.Rehydrate(
            record.Id,
            record.DepositId,
            record.DocumentReference,
            record.DocumentDate,
            record.TaxOfficePartyId,
            Money.FromCentimes(record.DocumentedDebtAmountCentimes),
            record.Notes,
            DateTimeOffset.FromUnixTimeMilliseconds(record.VerifiedAtUtcUnixMs));
}
