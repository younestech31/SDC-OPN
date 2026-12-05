using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>CRUD for the professional document studio templates (schema v19).</summary>
public sealed class SqliteDocumentTemplateRepository(SqliteOfficeDatabase database) : IDocumentTemplateRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<IReadOnlyList<DocumentTemplateData>> ListAsync(CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<DocumentTemplateData>>(async (context, token) =>
        {
            var records = await context.DocumentTemplates.AsNoTracking()
                .OrderBy(item => item.Category)
                .ThenBy(item => item.Name)
                .ToListAsync(token);
            return records.Select(FromRecord).ToArray();
        }, cancellationToken);

    public Task<DocumentTemplateData?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.DocumentTemplates.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);

    public Task<DocumentTemplateData?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("A template code is required.", nameof(code));

        return _database.WithContextAsync(async (context, token) =>
        {
            var normalized = code.Trim();
            var lowered = normalized.ToLowerInvariant();
            var record = await context.DocumentTemplates.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Code.ToLower() == lowered, token);
            return record is null ? null : FromRecord(record);
        }, cancellationToken);
    }

    public Task UpsertAsync(DocumentTemplateData template, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.DocumentTemplates.SingleOrDefaultAsync(
                item => item.Id == template.Id, token);
            if (record is null)
            {
                context.DocumentTemplates.Add(new DocumentTemplateRecord
                {
                    Id = template.Id,
                    Code = template.Code,
                    Name = template.Name,
                    Category = template.Category,
                    PaperSize = template.PaperSize,
                    Orientation = template.Orientation,
                    BodyHtml = template.BodyHtml,
                    IsActive = template.IsActive,
                    Version = template.Version,
                    CreatedAtUtcUnixMs = template.CreatedAtUtcUnixMs,
                    UpdatedAtUtcUnixMs = template.UpdatedAtUtcUnixMs
                });
            }
            else
            {
                record.Code = template.Code;
                record.Name = template.Name;
                record.Category = template.Category;
                record.PaperSize = template.PaperSize;
                record.Orientation = template.Orientation;
                record.BodyHtml = template.BodyHtml;
                record.IsActive = template.IsActive;
                record.Version = template.Version;
                record.UpdatedAtUtcUnixMs = template.UpdatedAtUtcUnixMs;
            }

            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A template id is required.", nameof(id));

        return _database.WithContextAsync(async (context, token) =>
        {
            var record = await context.DocumentTemplates.SingleOrDefaultAsync(
                item => item.Id == id, token);
            if (record is null)
                return false;
            context.DocumentTemplates.Remove(record);
            await context.SaveChangesAsync(token);
            return true;
        }, cancellationToken);
    }

    private static DocumentTemplateData FromRecord(DocumentTemplateRecord record) => new(
        record.Id,
        record.Code,
        record.Name,
        record.Category,
        record.PaperSize,
        record.Orientation,
        record.BodyHtml,
        record.IsActive,
        record.Version,
        record.CreatedAtUtcUnixMs,
        record.UpdatedAtUtcUnixMs);
}
