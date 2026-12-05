using NotaryPro.Application.Workspace.Models;
using NotaryPro.Application.Workspace.Requests;

namespace NotaryPro.Application.Workspace;

public interface IOfficePartyService
{
    Task<IReadOnlyList<OfficePartyListItem>> GetPartiesAsync(CancellationToken cancellationToken = default);
    Task<OfficePartyListItem> AddPartyAsync(AddOfficePartyRequest request, CancellationToken cancellationToken = default);
}
