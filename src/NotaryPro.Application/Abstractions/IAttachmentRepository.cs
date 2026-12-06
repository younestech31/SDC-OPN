namespace NotaryPro.Application.Abstractions;

/// <summary>
/// Binary attachment linked to an operational entity (schema v20). Content is
/// stored inside the encrypted database so every backup/restore carries it
/// automatically and no filesystem path is ever derived from user input.
/// </summary>
public sealed record AttachmentData(
    Guid Id,
    string LinkedType,
    string LinkedId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    byte[] Content,
    long CreatedAtUtcUnixMs);

public interface IAttachmentRepository
{
    Task AddAsync(AttachmentData attachment, CancellationToken cancellationToken = default);

    /// <summary>Full record including binary content; null when missing.</summary>
    Task<AttachmentData?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Metadata for a link; Content is always empty in the result.</summary>
    Task<IReadOnlyList<AttachmentData>> ListByLinkAsync(
        string linkedType,
        string linkedId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
