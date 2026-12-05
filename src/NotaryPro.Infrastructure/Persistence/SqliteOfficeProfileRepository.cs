using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>Single-row printable office profile (settings module).</summary>
public sealed class SqliteOfficeProfileRepository(SqliteOfficeDatabase database) : IOfficeProfileRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<OfficeProfileData?> GetAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.OfficeProfiles.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == OfficeProfileRecord.SingletonId, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task UpsertAsync(OfficeProfileData profile, long updatedAtUtcUnixMs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.OfficeProfiles.SingleOrDefaultAsync(
                item => item.Id == OfficeProfileRecord.SingletonId, token);

            if (record is null)
            {
                context.OfficeProfiles.Add(new OfficeProfileRecord
                {
                    Id = OfficeProfileRecord.SingletonId,
                    OfficeName = profile.OfficeName,
                    NotaryName = profile.NotaryName,
                    Address = profile.Address,
                    Wilaya = profile.Wilaya,
                    TaxId = profile.TaxId,
                    UpdatedAtUtcUnixMs = updatedAtUtcUnixMs
                });
            }
            else
            {
                record.OfficeName = profile.OfficeName;
                record.NotaryName = profile.NotaryName;
                record.Address = profile.Address;
                record.Wilaya = profile.Wilaya;
                record.TaxId = profile.TaxId;
                record.UpdatedAtUtcUnixMs = updatedAtUtcUnixMs;
            }

            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    private static OfficeProfileData FromRecord(OfficeProfileRecord record) =>
        new(record.OfficeName, record.NotaryName, record.Address, record.Wilaya, record.TaxId,
            record.UpdatedAtUtcUnixMs);
}
