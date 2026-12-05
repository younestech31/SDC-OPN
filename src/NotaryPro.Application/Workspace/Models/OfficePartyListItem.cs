using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Workspace.Models;

public sealed record OfficePartyListItem(
    Guid Id,
    Guid OfficeFileId,
    string OfficeFileReference,
    string FullName,
    OfficePartyRole Role,
    DateTimeOffset CreatedAtUtc);
