namespace NotaryPro.Application.Exceptions;

/// <summary>
/// The encrypted database snapshot is valid, but exceeds the configured
/// maximum that the current API export/restore transport can safely round-trip.
/// </summary>
public sealed class BackupExportSizeLimitExceededException(
    long actualSizeBytes,
    long maximumSizeBytes)
    : Exception("The encrypted backup exceeds the maximum size supported by the API export transport.")
{
    public long ActualSizeBytes { get; } = actualSizeBytes;
    public long MaximumSizeBytes { get; } = maximumSizeBytes;
}
