namespace NotaryPro.Application.Exceptions;

public sealed class OfficeFileNotFoundException(Guid officeFileId)
    : Exception($"Office file '{officeFileId}' was not found.")
{
    public Guid OfficeFileId { get; } = officeFileId;
}
