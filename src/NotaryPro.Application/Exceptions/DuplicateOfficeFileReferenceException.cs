namespace NotaryPro.Application.Exceptions;

public sealed class DuplicateOfficeFileReferenceException(string reference)
    : Exception($"An office file with reference '{reference}' already exists.")
{
    public string Reference { get; } = reference;
}
