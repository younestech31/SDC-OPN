namespace NotaryPro.Application.Abstractions;

public static class DocumentTemplateVersionStatus
{
    public const string Draft = "Draft";
    public const string Approved = "Approved";
    public const string Retired = "Retired";
}

public static class IssuedDocumentStatus
{
    public const string Issued = "Issued";
    public const string Superseded = "Superseded";
}

public static class DocumentEventTypes
{
    public const string TemplateVersionCreated = "TemplateVersionCreated";
    public const string TemplateVersionApproved = "TemplateVersionApproved";
    public const string PreviewGenerated = "PreviewGenerated";
    public const string Issued = "Issued";
    public const string Revised = "Revised";
    public const string PdfDownloaded = "PdfDownloaded";
}

public sealed record DocumentTemplateVersionData(
    Guid Id,
    Guid TemplateId,
    int VersionNumber,
    string Status,
    string DocumentType,
    string Title,
    string PaperSize,
    string Orientation,
    string ComponentsJson,
    string? Notes,
    long CreatedAtUtcUnixMs,
    long? ApprovedAtUtcUnixMs);

public sealed record IssuedDocumentData(
    Guid Id,
    string DocumentNumber,
    string DocumentType,
    Guid TemplateId,
    Guid TemplateVersionId,
    string SourceEntityType,
    string SourceEntityId,
    string? AccountCode,
    string? IdempotencyKey,
    byte[] PdfBytes,
    long SizeBytes,
    string Sha256,
    string DataSnapshotJson,
    string Status,
    Guid? RevisesDocumentId,
    string? RevisionReason,
    long IssuedAtUtcUnixMs);

public sealed record IssuedDocumentSummaryData(
    Guid Id,
    string DocumentNumber,
    string DocumentType,
    Guid TemplateId,
    Guid TemplateVersionId,
    int TemplateVersionNumber,
    string SourceEntityType,
    string SourceEntityId,
    string? AccountCode,
    long SizeBytes,
    string Sha256,
    string Status,
    Guid? RevisesDocumentId,
    string? RevisionReason,
    long IssuedAtUtcUnixMs);

public sealed record DocumentEventData(
    Guid Id,
    Guid? IssuedDocumentId,
    Guid? TemplateVersionId,
    string EventType,
    string? Detail,
    long OccurredAtUtcUnixMs);

/// <summary>
/// Persistence contract for versioned AST templates, immutable issued PDF
/// documents, revision chains, and append-only document events (schema v21).
/// </summary>
public interface IDocumentArchiveRepository
{
    Task<IReadOnlyList<DocumentTemplateVersionData>> ListTemplateVersionsAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<DocumentTemplateVersionData?> GetTemplateVersionByIdAsync(
        Guid versionId,
        CancellationToken cancellationToken = default);

    Task<DocumentTemplateVersionData?> GetLatestApprovedVersionAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<DocumentTemplateVersionData?> GetLatestApprovedVersionByTypeAsync(
        string documentType,
        CancellationToken cancellationToken = default);

    Task<DocumentTemplateVersionData> CreateDraftVersionAsync(
        Guid templateId,
        string documentType,
        string title,
        string paperSize,
        string orientation,
        string componentsJson,
        string? notes,
        long createdAtUtcUnixMs,
        CancellationToken cancellationToken = default);

    Task<DocumentTemplateVersionData> ApproveTemplateVersionAsync(
        Guid versionId,
        long approvedAtUtcUnixMs,
        CancellationToken cancellationToken = default);

    Task<string> AllocateNextDocumentNumberAsync(
        int year,
        CancellationToken cancellationToken = default);

    Task<IssuedDocumentData?> GetIssuedDocumentByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IssuedDocumentData?> GetIssuedDocumentByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IssuedDocumentSummaryData>> ListIssuedDocumentsAsync(
        string? documentType = null,
        string? sourceEntityType = null,
        string? sourceEntityId = null,
        CancellationToken cancellationToken = default);

    Task<IssuedDocumentData> IssueDocumentAtomicAsync(
        IssuedDocumentData document,
        string eventDetail,
        CancellationToken cancellationToken = default);

    Task<IssuedDocumentData> ReviseDocumentAtomicAsync(
        Guid priorDocumentId,
        IssuedDocumentData revisionDocument,
        string eventDetail,
        CancellationToken cancellationToken = default);

    Task AppendEventAsync(
        DocumentEventData documentEvent,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentEventData>> ListEventsForDocumentAsync(
        Guid issuedDocumentId,
        CancellationToken cancellationToken = default);
}
