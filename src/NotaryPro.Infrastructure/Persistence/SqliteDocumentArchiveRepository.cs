using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// SQLite/SQLCipher persistence for versioned regulated document templates,
/// immutable issued PDF archive records, revision chains, and audit events (v21).
/// </summary>
public sealed class SqliteDocumentArchiveRepository(SqliteOfficeDatabase database) : IDocumentArchiveRepository
{
    private readonly SqliteOfficeDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public Task<IReadOnlyList<DocumentTemplateVersionData>> ListTemplateVersionsAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        if (templateId == Guid.Empty)
            throw new ArgumentException("Template ID is required.", nameof(templateId));

        return _database.WithContextAsync<IReadOnlyList<DocumentTemplateVersionData>>(async (context, token) =>
        {
            var rows = await context.DocumentTemplateVersions.AsNoTracking()
                .Where(v => v.TemplateId == templateId)
                .OrderByDescending(v => v.VersionNumber)
                .ToListAsync(token);
            return rows.Select(ToVersionData).ToArray();
        }, cancellationToken);
    }

    public Task<DocumentTemplateVersionData?> GetTemplateVersionByIdAsync(
        Guid versionId,
        CancellationToken cancellationToken = default)
    {
        if (versionId == Guid.Empty)
            return Task.FromResult<DocumentTemplateVersionData?>(null);

        return _database.WithContextAsync(async (context, token) =>
        {
            var row = await context.DocumentTemplateVersions.AsNoTracking()
                .SingleOrDefaultAsync(v => v.Id == versionId, token);
            return row is null ? null : ToVersionData(row);
        }, cancellationToken);
    }

    public Task<DocumentTemplateVersionData?> GetLatestApprovedVersionAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        if (templateId == Guid.Empty)
            return Task.FromResult<DocumentTemplateVersionData?>(null);

        return _database.WithContextAsync(async (context, token) =>
        {
            var row = await context.DocumentTemplateVersions.AsNoTracking()
                .Where(v => v.TemplateId == templateId && v.Status == DocumentTemplateVersionStatus.Approved)
                .OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync(token);
            return row is null ? null : ToVersionData(row);
        }, cancellationToken);
    }

    public Task<DocumentTemplateVersionData?> GetLatestApprovedVersionByTypeAsync(
        string documentType,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(documentType))
            return Task.FromResult<DocumentTemplateVersionData?>(null);

        var normType = documentType.Trim().ToLowerInvariant();
        return _database.WithContextAsync(async (context, token) =>
        {
            var row = await context.DocumentTemplateVersions.AsNoTracking()
                .Where(v => v.DocumentType == normType && v.Status == DocumentTemplateVersionStatus.Approved)
                .OrderByDescending(v => v.ApprovedAtUtcUnixMs ?? v.CreatedAtUtcUnixMs)
                .ThenByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync(token);
            return row is null ? null : ToVersionData(row);
        }, cancellationToken);
    }

    public Task<DocumentTemplateVersionData> CreateDraftVersionAsync(
        Guid templateId,
        string documentType,
        string title,
        string paperSize,
        string orientation,
        string componentsJson,
        string? notes,
        long createdAtUtcUnixMs,
        CancellationToken cancellationToken = default)
    {
        if (templateId == Guid.Empty)
            throw new ArgumentException("Template ID is required.", nameof(templateId));

        return _database.WithContextAsync(async (context, token) =>
        {
            await using var tx = await context.Database.BeginTransactionAsync(token);

            var templateExists = await context.DocumentTemplates.AsNoTracking()
                .AnyAsync(t => t.Id == templateId, token);
            if (!templateExists)
                throw new InvalidOperationException("القالب الأساسي غير موجود.");

            var maxVersion = await context.DocumentTemplateVersions.AsNoTracking()
                .Where(v => v.TemplateId == templateId)
                .MaxAsync(v => (int?)v.VersionNumber, token) ?? 0;

            var record = new DocumentTemplateVersionRecord
            {
                Id = Guid.NewGuid(),
                TemplateId = templateId,
                VersionNumber = maxVersion + 1,
                Status = DocumentTemplateVersionStatus.Draft,
                DocumentType = documentType.Trim().ToLowerInvariant(),
                Title = title.Trim(),
                PaperSize = paperSize.Trim(),
                Orientation = orientation.Trim(),
                ComponentsJson = componentsJson,
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                CreatedAtUtcUnixMs = createdAtUtcUnixMs,
                ApprovedAtUtcUnixMs = null
            };

            context.DocumentTemplateVersions.Add(record);
            context.DocumentEvents.Add(new DocumentEventRecord
            {
                Id = Guid.NewGuid(),
                IssuedDocumentId = null,
                TemplateVersionId = record.Id,
                EventType = DocumentEventTypes.TemplateVersionCreated,
                Detail = $"إنشاء مسودة قالب v{record.VersionNumber} ({record.DocumentType})",
                OccurredAtUtcUnixMs = createdAtUtcUnixMs
            });

            await context.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return ToVersionData(record);
        }, cancellationToken);
    }

    public Task<DocumentTemplateVersionData> ApproveTemplateVersionAsync(
        Guid versionId,
        long approvedAtUtcUnixMs,
        CancellationToken cancellationToken = default)
    {
        if (versionId == Guid.Empty)
            throw new ArgumentException("Version ID is required.", nameof(versionId));

        return _database.WithContextAsync(async (context, token) =>
        {
            await using var tx = await context.Database.BeginTransactionAsync(token);

            var target = await context.DocumentTemplateVersions
                .SingleOrDefaultAsync(v => v.Id == versionId, token)
                ?? throw new InvalidOperationException("إصدار القالب غير موجود.");

            if (target.Status == DocumentTemplateVersionStatus.Approved)
            {
                await tx.CommitAsync(token);
                return ToVersionData(target);
            }

            if (target.Status != DocumentTemplateVersionStatus.Draft)
                throw new InvalidOperationException("لا يمكن اعتماد إصدار قالب متقاعد.");

            var priorApproved = await context.DocumentTemplateVersions
                .Where(v => v.TemplateId == target.TemplateId
                    && v.Id != target.Id
                    && v.Status == DocumentTemplateVersionStatus.Approved)
                .ToListAsync(token);

            foreach (var old in priorApproved)
                old.Status = DocumentTemplateVersionStatus.Retired;

            target.Status = DocumentTemplateVersionStatus.Approved;
            target.ApprovedAtUtcUnixMs = approvedAtUtcUnixMs;

            var header = await context.DocumentTemplates
                .SingleOrDefaultAsync(t => t.Id == target.TemplateId, token);
            if (header is not null)
            {
                header.Name = target.Title;
                header.PaperSize = target.PaperSize;
                header.Orientation = target.Orientation;
                header.Version = target.VersionNumber;
                header.UpdatedAtUtcUnixMs = approvedAtUtcUnixMs;
            }

            context.DocumentEvents.Add(new DocumentEventRecord
            {
                Id = Guid.NewGuid(),
                IssuedDocumentId = null,
                TemplateVersionId = target.Id,
                EventType = DocumentEventTypes.TemplateVersionApproved,
                Detail = $"اعتماد إصدار القالب v{target.VersionNumber} ({target.DocumentType})",
                OccurredAtUtcUnixMs = approvedAtUtcUnixMs
            });

            await context.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return ToVersionData(target);
        }, cancellationToken);
    }

    public Task<string> AllocateNextDocumentNumberAsync(
        int year,
        CancellationToken cancellationToken = default)
    {
        if (year is < 2000 or > 9999)
            throw new ArgumentOutOfRangeException(nameof(year));

        var prefix = $"DOC-{year:D4}-";
        return _database.WithContextAsync(async (context, token) =>
        {
            var existingNumbers = await context.IssuedDocuments.AsNoTracking()
                .Where(d => d.DocumentNumber.StartsWith(prefix))
                .Select(d => d.DocumentNumber)
                .ToListAsync(token);

            var maxSeq = 0;
            foreach (var num in existingNumbers)
            {
                var suffix = num.AsSpan(prefix.Length);
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    && parsed > maxSeq)
                {
                    maxSeq = parsed;
                }
            }

            return $"{prefix}{maxSeq + 1:D6}";
        }, cancellationToken);
    }

    public Task<IssuedDocumentData?> GetIssuedDocumentByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            return Task.FromResult<IssuedDocumentData?>(null);

        return _database.WithContextAsync(async (context, token) =>
        {
            var row = await context.IssuedDocuments.AsNoTracking()
                .SingleOrDefaultAsync(d => d.Id == id, token);
            return row is null ? null : ToIssuedData(row);
        }, cancellationToken);
    }

    public Task<IssuedDocumentData?> GetIssuedDocumentByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return Task.FromResult<IssuedDocumentData?>(null);

        var key = idempotencyKey.Trim();
        return _database.WithContextAsync(async (context, token) =>
        {
            var row = await context.IssuedDocuments.AsNoTracking()
                .SingleOrDefaultAsync(d => d.IdempotencyKey == key, token);
            return row is null ? null : ToIssuedData(row);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<IssuedDocumentSummaryData>> ListIssuedDocumentsAsync(
        string? documentType = null,
        string? sourceEntityType = null,
        string? sourceEntityId = null,
        CancellationToken cancellationToken = default) =>
        _database.WithContextAsync<IReadOnlyList<IssuedDocumentSummaryData>>(async (context, token) =>
        {
            var query = context.IssuedDocuments.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(documentType))
            {
                var dt = documentType.Trim().ToLowerInvariant();
                query = query.Where(d => d.DocumentType == dt);
            }

            if (!string.IsNullOrWhiteSpace(sourceEntityType))
            {
                var st = sourceEntityType.Trim();
                query = query.Where(d => d.SourceEntityType == st);
            }

            if (!string.IsNullOrWhiteSpace(sourceEntityId))
            {
                var sid = sourceEntityId.Trim();
                query = query.Where(d => d.SourceEntityId == sid);
            }

            var rows = await query
                .OrderByDescending(d => d.IssuedAtUtcUnixMs)
                .Select(d => new IssuedDocumentSummaryData(
                    d.Id,
                    d.DocumentNumber,
                    d.DocumentType,
                    d.TemplateId,
                    d.TemplateVersionId,
                    d.TemplateVersion != null ? d.TemplateVersion.VersionNumber : 1,
                    d.SourceEntityType,
                    d.SourceEntityId,
                    d.AccountCode,
                    d.SizeBytes,
                    d.Sha256,
                    d.Status,
                    d.RevisesDocumentId,
                    d.RevisionReason,
                    d.IssuedAtUtcUnixMs))
                .ToListAsync(token);

            return rows;
        }, cancellationToken);

    public Task<IssuedDocumentData> IssueDocumentAtomicAsync(
        IssuedDocumentData document,
        string eventDetail,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        return _database.WithContextAsync(async (context, token) =>
        {
            if (!string.IsNullOrWhiteSpace(document.IdempotencyKey))
            {
                var existing = await context.IssuedDocuments.AsNoTracking()
                    .SingleOrDefaultAsync(d => d.IdempotencyKey == document.IdempotencyKey, token);
                if (existing is not null)
                    return ToIssuedData(existing);
            }

            await using var tx = await context.Database.BeginTransactionAsync(token);

            var record = ToIssuedRecord(document);
            context.IssuedDocuments.Add(record);
            context.DocumentEvents.Add(new DocumentEventRecord
            {
                Id = Guid.NewGuid(),
                IssuedDocumentId = record.Id,
                TemplateVersionId = record.TemplateVersionId,
                EventType = DocumentEventTypes.Issued,
                Detail = eventDetail,
                OccurredAtUtcUnixMs = record.IssuedAtUtcUnixMs
            });

            await context.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return ToIssuedData(record);
        }, cancellationToken);
    }

    public Task<IssuedDocumentData> ReviseDocumentAtomicAsync(
        Guid priorDocumentId,
        IssuedDocumentData revisionDocument,
        string eventDetail,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(revisionDocument);
        if (priorDocumentId == Guid.Empty)
            throw new ArgumentException("Prior document ID is required.", nameof(priorDocumentId));

        return _database.WithContextAsync(async (context, token) =>
        {
            if (!string.IsNullOrWhiteSpace(revisionDocument.IdempotencyKey))
            {
                var existing = await context.IssuedDocuments.AsNoTracking()
                    .SingleOrDefaultAsync(d => d.IdempotencyKey == revisionDocument.IdempotencyKey, token);
                if (existing is not null)
                    return ToIssuedData(existing);
            }

            await using var tx = await context.Database.BeginTransactionAsync(token);

            var prior = await context.IssuedDocuments
                .SingleOrDefaultAsync(d => d.Id == priorDocumentId, token)
                ?? throw new InvalidOperationException("الوثيقة الأصلية غير موجودة.");

            if (prior.Status != IssuedDocumentStatus.Issued)
                throw new InvalidOperationException("تم استبدال هذه الوثيقة بتصحيح سابق بالفعل؛ أنشئ التصحيح من أحدث نسخة صادرة.");

            prior.Status = IssuedDocumentStatus.Superseded;

            var record = ToIssuedRecord(revisionDocument with { RevisesDocumentId = prior.Id });
            context.IssuedDocuments.Add(record);
            context.DocumentEvents.Add(new DocumentEventRecord
            {
                Id = Guid.NewGuid(),
                IssuedDocumentId = record.Id,
                TemplateVersionId = record.TemplateVersionId,
                EventType = DocumentEventTypes.Revised,
                Detail = eventDetail,
                OccurredAtUtcUnixMs = record.IssuedAtUtcUnixMs
            });

            await context.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return ToIssuedData(record);
        }, cancellationToken);
    }

    public Task AppendEventAsync(
        DocumentEventData documentEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documentEvent);

        return _database.WithContextAsync(async (context, token) =>
        {
            context.DocumentEvents.Add(new DocumentEventRecord
            {
                Id = documentEvent.Id == Guid.Empty ? Guid.NewGuid() : documentEvent.Id,
                IssuedDocumentId = documentEvent.IssuedDocumentId,
                TemplateVersionId = documentEvent.TemplateVersionId,
                EventType = documentEvent.EventType,
                Detail = documentEvent.Detail,
                OccurredAtUtcUnixMs = documentEvent.OccurredAtUtcUnixMs
            });
            await context.SaveChangesAsync(token);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<DocumentEventData>> ListEventsForDocumentAsync(
        Guid issuedDocumentId,
        CancellationToken cancellationToken = default)
    {
        if (issuedDocumentId == Guid.Empty)
            return Task.FromResult<IReadOnlyList<DocumentEventData>>(Array.Empty<DocumentEventData>());

        return _database.WithContextAsync<IReadOnlyList<DocumentEventData>>(async (context, token) =>
        {
            var rows = await context.DocumentEvents.AsNoTracking()
                .Where(e => e.IssuedDocumentId == issuedDocumentId)
                .OrderBy(e => e.OccurredAtUtcUnixMs)
                .ToListAsync(token);
            return rows.Select(e => new DocumentEventData(
                e.Id,
                e.IssuedDocumentId,
                e.TemplateVersionId,
                e.EventType,
                e.Detail,
                e.OccurredAtUtcUnixMs)).ToArray();
        }, cancellationToken);
    }

    private static DocumentTemplateVersionData ToVersionData(DocumentTemplateVersionRecord r) => new(
        r.Id,
        r.TemplateId,
        r.VersionNumber,
        r.Status,
        r.DocumentType,
        r.Title,
        r.PaperSize,
        r.Orientation,
        r.ComponentsJson,
        r.Notes,
        r.CreatedAtUtcUnixMs,
        r.ApprovedAtUtcUnixMs);

    private static IssuedDocumentData ToIssuedData(IssuedDocumentRecord r) => new(
        r.Id,
        r.DocumentNumber,
        r.DocumentType,
        r.TemplateId,
        r.TemplateVersionId,
        r.SourceEntityType,
        r.SourceEntityId,
        r.AccountCode,
        r.IdempotencyKey,
        r.PdfBytes,
        r.SizeBytes,
        r.Sha256,
        r.DataSnapshotJson,
        r.Status,
        r.RevisesDocumentId,
        r.RevisionReason,
        r.IssuedAtUtcUnixMs);

    private static IssuedDocumentRecord ToIssuedRecord(IssuedDocumentData d) => new()
    {
        Id = d.Id,
        DocumentNumber = d.DocumentNumber,
        DocumentType = d.DocumentType,
        TemplateId = d.TemplateId,
        TemplateVersionId = d.TemplateVersionId,
        SourceEntityType = d.SourceEntityType,
        SourceEntityId = d.SourceEntityId,
        AccountCode = d.AccountCode,
        IdempotencyKey = d.IdempotencyKey,
        PdfBytes = d.PdfBytes,
        SizeBytes = d.SizeBytes,
        Sha256 = d.Sha256,
        DataSnapshotJson = d.DataSnapshotJson,
        Status = d.Status,
        RevisesDocumentId = d.RevisesDocumentId,
        RevisionReason = d.RevisionReason,
        IssuedAtUtcUnixMs = d.IssuedAtUtcUnixMs
    };
}
