namespace NotaryPro.Application.Abstractions;

/// <summary>Printable office identity used on reports and statements.</summary>
public sealed record OfficeProfileData(
    string OfficeName,
    string NotaryName,
    string Address,
    string Wilaya,
    string TaxId,
    long UpdatedAtUtcUnixMs = 0);

public interface IOfficeProfileRepository
{
    Task<OfficeProfileData?> GetAsync(CancellationToken cancellationToken = default);

    Task UpsertAsync(OfficeProfileData profile, long updatedAtUtcUnixMs, CancellationToken cancellationToken = default);
}
