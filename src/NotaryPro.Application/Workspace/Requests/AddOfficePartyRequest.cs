using NotaryPro.Domain.Parties;

namespace NotaryPro.Application.Workspace.Requests;

public sealed record AddOfficePartyRequest(Guid OfficeFileId, string FullName, OfficePartyRole Role);
