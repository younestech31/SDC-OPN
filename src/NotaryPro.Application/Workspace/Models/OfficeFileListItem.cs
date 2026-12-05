using NotaryPro.Domain.Files;

namespace NotaryPro.Application.Workspace.Models;

public sealed record OfficeFileListItem(
    Guid Id,
    string Reference,
    string Title,
    DateOnly OpenedOn,
    OfficeFileStatus Status);
