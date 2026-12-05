namespace NotaryPro.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
