namespace NotaryPro.Domain.Files;

public sealed class OfficeFile
{
    private OfficeFile(
        Guid id,
        string reference,
        string title,
        DateOnly openedOn,
        OfficeFileStatus status,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        Reference = reference;
        Title = title;
        OpenedOn = openedOn;
        Status = status;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }
    public string Reference { get; }
    public string Title { get; }
    public DateOnly OpenedOn { get; }
    public OfficeFileStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; }

    public static OfficeFile Create(
        string reference,
        string title,
        DateOnly openedOn,
        DateTimeOffset createdAtUtc)
    {
        var normalizedReference = NormalizeRequired(reference, nameof(reference), 40);
        var normalizedTitle = NormalizeRequired(title, nameof(title), 160);

        if (openedOn == DateOnly.MinValue)
        {
            throw new ArgumentException("A valid opening date is required.", nameof(openedOn));
        }

        return new OfficeFile(
            Guid.NewGuid(),
            normalizedReference,
            normalizedTitle,
            openedOn,
            OfficeFileStatus.Open,
            createdAtUtc.ToUniversalTime());
    }

    /// <summary>
    /// Rebuilds a previously persisted file while reusing the domain validation rules.
    /// This is intended for infrastructure repositories, not user input.
    /// </summary>
    public static OfficeFile Rehydrate(
        Guid id,
        string reference,
        string title,
        DateOnly openedOn,
        OfficeFileStatus status,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A valid file identifier is required.", nameof(id));
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status));

        var validated = Create(reference, title, openedOn, createdAtUtc);
        return new OfficeFile(
            id,
            validated.Reference,
            validated.Title,
            validated.OpenedOn,
            status,
            validated.CreatedAtUtc);
    }

    public void Close()
    {
        if (Status != OfficeFileStatus.Open)
        {
            throw new InvalidOperationException("Only an open file can be closed.");
        }

        Status = OfficeFileStatus.Closed;
    }

    public void Archive()
    {
        if (Status == OfficeFileStatus.Open)
        {
            throw new InvalidOperationException("Close the file before archiving it.");
        }

        Status = OfficeFileStatus.Archived;
    }

    private static string NormalizeRequired(string? value, string parameterName, int maxLength)
    {
        var normalized = value?.Trim();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("A value is required.", parameterName);
        }

        if (normalized.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(parameterName, $"Maximum length is {maxLength} characters.");
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException("Control characters are not allowed.", parameterName);
        }

        return normalized;
    }
}
