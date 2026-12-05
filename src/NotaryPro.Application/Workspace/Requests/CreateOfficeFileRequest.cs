namespace NotaryPro.Application.Workspace.Requests;

public sealed record CreateOfficeFileRequest(
    string Reference,
    string Title,
    DateOnly OpenedOn);
