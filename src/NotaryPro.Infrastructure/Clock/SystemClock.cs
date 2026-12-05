using NotaryPro.Application.Abstractions;

namespace NotaryPro.Infrastructure.Clock;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
