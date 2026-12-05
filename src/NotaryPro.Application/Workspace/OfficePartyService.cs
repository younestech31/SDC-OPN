using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace.Models;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Workspace;

public sealed class OfficePartyService(
    IOfficeFileRepository officeFiles,
    IOfficePartyRepository parties,
    IClock clock) : IOfficePartyService
{
    public async Task<IReadOnlyList<OfficePartyListItem>> GetPartiesAsync(
        CancellationToken cancellationToken = default)
    {
        var files = await officeFiles.ListAsync(cancellationToken);
        var references = files.ToDictionary(x => x.Id, x => x.Reference);
        var items = await parties.ListAsync(cancellationToken);
        return items.Select(party => ToListItem(
            party,
            references.GetValueOrDefault(party.OfficeFileId, "ملف غير معروف"))).ToArray();
    }

    public async Task<OfficePartyListItem> AddPartyAsync(
        AddOfficePartyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var file = await officeFiles.GetByIdAsync(request.OfficeFileId, cancellationToken);
        if (file is null)
            throw new OfficeFileNotFoundException(request.OfficeFileId);

        var party = OfficeParty.Create(request.OfficeFileId, request.FullName, request.Role, clock.UtcNow);
        await parties.AddAsync(party, cancellationToken);
        return ToListItem(party, file.Reference);
    }

    private static OfficePartyListItem ToListItem(OfficeParty party, string fileReference) =>
        new(party.Id, party.OfficeFileId, fileReference, party.FullName, party.Role, party.CreatedAtUtc);
}
