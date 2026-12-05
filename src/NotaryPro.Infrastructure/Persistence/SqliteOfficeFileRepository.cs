using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Domain.Files;

namespace NotaryPro.Infrastructure.Persistence;

public sealed class SqliteOfficeFileRepository(SqliteOfficeDatabase database) : IOfficeFileRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(OfficeFile officeFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(officeFile);

        return _database.WithContextAsync(async (context, token) =>
        {
            context.OfficeFiles.Add(ToRecord(officeFile));
            try
            {
                await context.SaveChangesAsync(token);
            }
            catch (DbUpdateException exception)
                when (exception.InnerException is SqliteException sqlite
                      && sqlite.SqliteErrorCode == 19
                      && sqlite.Message.Contains("office_files.reference", StringComparison.OrdinalIgnoreCase))
            {
                throw new DuplicateOfficeFileReferenceException(officeFile.Reference);
            }
        }, cancellationToken);
    }

    public Task UpdateAsync(OfficeFile officeFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(officeFile);

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.OfficeFiles.SingleOrDefaultAsync(
                item => item.Id == officeFile.Id, token);

            if (record is null)
                throw new KeyNotFoundException($"Office file '{officeFile.Id}' does not exist.");

            record.Reference = officeFile.Reference;
            record.Title = officeFile.Title;
            record.OpenedOn = officeFile.OpenedOn;
            record.Status = officeFile.Status;
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<OfficeFile?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.OfficeFiles.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<IReadOnlyList<OfficeFile>> ListAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<OfficeFile>>(async (context, token) =>
        {
            var records = await context.OfficeFiles.AsNoTracking()
                .OrderByDescending(item => item.CreatedAtUtcUnixMs)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    private static OfficeFileRecord ToRecord(OfficeFile officeFile) => new()
    {
        Id = officeFile.Id,
        Reference = officeFile.Reference,
        Title = officeFile.Title,
        OpenedOn = officeFile.OpenedOn,
        Status = officeFile.Status,
        CreatedAtUtcUnixMs = officeFile.CreatedAtUtc.ToUnixTimeMilliseconds()
    };

    private static OfficeFile FromRecord(OfficeFileRecord record) =>
        OfficeFile.Rehydrate(
            record.Id,
            record.Reference,
            record.Title,
            record.OpenedOn,
            record.Status,
            DateTimeOffset.FromUnixTimeMilliseconds(record.CreatedAtUtcUnixMs));
}
