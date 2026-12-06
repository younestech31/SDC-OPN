using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>Attachment storage inside the encrypted database (schema v20).</summary>
public sealed class SqliteAttachmentRepository(SqliteOfficeDatabase database) : IAttachmentRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task AddAsync(AttachmentData attachment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (attachment.Content is null || attachment.Content.Length == 0)
            throw new ArgumentException("Attachment content is required.", nameof(attachment));
        if (attachment.Content.LongLength != attachment.SizeBytes)
            throw new ArgumentException("Attachment size does not match its content.", nameof(attachment));

        return _database.WithContextAsync(async (context, token) =>
        {
            context.AttachmentRecords.Add(new AttachmentRecord
            {
                Id = attachment.Id,
                LinkedType = attachment.LinkedType,
                LinkedId = attachment.LinkedId,
                FileName = attachment.FileName,
                ContentType = attachment.ContentType,
                SizeBytes = attachment.SizeBytes,
                Sha256 = attachment.Sha256,
                Content = attachment.Content,
                CreatedAtUtcUnixMs = attachment.CreatedAtUtcUnixMs,
            });
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<AttachmentData?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.AttachmentRecords.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id, token);
            return record is null ? null : FromRecord(record, includeContent: true);
        }, cancellationToken);

    public Task<IReadOnlyList<AttachmentData>> ListByLinkAsync(
        string linkedType,
        string linkedId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(linkedType))
            throw new ArgumentException("A linked type is required.", nameof(linkedType));
        if (string.IsNullOrWhiteSpace(linkedId))
            throw new ArgumentException("A linked id is required.", nameof(linkedId));

        return _database.WithContextAsync<IReadOnlyList<AttachmentData>>(async (context, token) =>
        {
            var normalizedType = linkedType.Trim();
            var normalizedId = linkedId.Trim();
            var records = await context.AttachmentRecords.AsNoTracking()
                .Where(item => item.LinkedType == normalizedType && item.LinkedId == normalizedId)
                .OrderByDescending(item => item.CreatedAtUtcUnixMs)
                .ThenBy(item => item.FileName)
                .ToListAsync(token);
            return records.Select(record => FromRecord(record, includeContent: false)).ToArray();
        }, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.AttachmentRecords.SingleOrDefaultAsync(item => item.Id == id, token);
            if (record is null)
                return false;
            context.AttachmentRecords.Remove(record);
            await context.SaveChangesAsync(token);
            return true;
        }, cancellationToken);

    private static AttachmentData FromRecord(AttachmentRecord record, bool includeContent) => new(
        record.Id,
        record.LinkedType,
        record.LinkedId,
        record.FileName,
        record.ContentType,
        record.SizeBytes,
        record.Sha256,
        includeContent ? record.Content : Array.Empty<byte>(),
        record.CreatedAtUtcUnixMs);
}
