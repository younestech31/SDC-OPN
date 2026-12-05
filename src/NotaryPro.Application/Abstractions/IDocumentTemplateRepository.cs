namespace NotaryPro.Application.Abstractions;

/// <summary>Editable document template for the professional document studio (schema v19).</summary>
public sealed record DocumentTemplateData(
    Guid Id,
    string Code,
    string Name,
    string Category,
    string PaperSize,
    string Orientation,
    string BodyHtml,
    bool IsActive,
    int Version,
    long CreatedAtUtcUnixMs,
    long UpdatedAtUtcUnixMs);

/// <summary>CRUD for document templates (printable / exportable documents).</summary>
public interface IDocumentTemplateRepository
{
    Task<IReadOnlyList<DocumentTemplateData>> ListAsync(CancellationToken cancellationToken = default);

    Task<DocumentTemplateData?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<DocumentTemplateData?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);

    Task UpsertAsync(DocumentTemplateData template, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
