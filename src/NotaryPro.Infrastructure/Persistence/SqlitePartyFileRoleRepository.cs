using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Parties;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqlitePartyFileRoleRepository(
    SqliteOfficeDatabase database) : IPartyFileRoleRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(PartyFileRole role, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        return _database.WithContextAsync(async (context, token) =>
        {
            var partyExists = await context.Parties.AsNoTracking()
                .AnyAsync(item => item.Id == role.PartyId, token);
            if (!partyExists)
                throw new KeyNotFoundException($"Party '{role.PartyId}' does not exist.");

            var fileExists = await context.OfficeFiles.AsNoTracking()
                .AnyAsync(item => item.Id == role.OfficeFileId, token);
            if (!fileExists)
                throw new KeyNotFoundException($"Office file '{role.OfficeFileId}' does not exist.");

            var duplicate = await context.PartyFileRoles.AsNoTracking()
                .AnyAsync(item => item.PartyId == role.PartyId
                    && item.OfficeFileId == role.OfficeFileId
                    && item.Role == role.Role, token);
            if (duplicate)
                throw new InvalidOperationException("This party already has the selected role in this office file.");

            context.PartyFileRoles.Add(ToRecord(role));
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<PartyFileRole>> ListAllAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<PartyFileRole>>(async (context, token) =>
        {
            var records = await context.PartyFileRoles.AsNoTracking()
                .OrderBy(item => item.OfficeFileId)
                .ThenBy(item => item.PartyId)
                .ThenBy(item => item.Role)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<PartyFileRole>> ListByFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<PartyFileRole>>(async (context, token) =>
        {
            var records = await context.PartyFileRoles.AsNoTracking()
                .Where(item => item.OfficeFileId == officeFileId)
                .OrderBy(item => item.Role)
                .ThenBy(item => item.PartyId)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<IReadOnlyList<PartyFileRole>> ListByPartyAsync(
        Guid partyId,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<PartyFileRole>>(async (context, token) =>
        {
            var records = await context.PartyFileRoles.AsNoTracking()
                .Where(item => item.PartyId == partyId)
                .OrderBy(item => item.OfficeFileId)
                .ThenBy(item => item.Role)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    private static PartyFileRoleRecord ToRecord(PartyFileRole role) => new()
    {
        Id = role.Id,
        PartyId = role.PartyId,
        OfficeFileId = role.OfficeFileId,
        Role = role.Role,
        CreatedAtUtcUnixMs = role.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static PartyFileRole FromRecord(PartyFileRoleRecord record) =>
        PartyFileRole.Rehydrate(
            record.Id,
            record.PartyId,
            record.OfficeFileId,
            record.Role,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));
}
