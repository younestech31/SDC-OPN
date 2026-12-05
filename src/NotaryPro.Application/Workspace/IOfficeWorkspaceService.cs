using NotaryPro.Application.Workspace.Models;
using NotaryPro.Application.Workspace.Requests;

namespace NotaryPro.Application.Workspace;

public interface IOfficeWorkspaceService
{
    Task<IReadOnlyList<OfficeFileListItem>> GetFilesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashMovementListItem>> GetRecentMovementsAsync(
        int take = 50,
        CancellationToken cancellationToken = default);
    Task<OfficeDashboardSnapshot> GetDashboardAsync(CancellationToken cancellationToken = default);
    Task<OfficeFileListItem> CreateFileAsync(
        CreateOfficeFileRequest request,
        CancellationToken cancellationToken = default);
    Task<OfficeFileListItem> CloseFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default);
    Task<OfficeFileListItem> ArchiveFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default);
    Task<CashMovementListItem> RegisterMovementAsync(
        RegisterCashMovementRequest request,
        CancellationToken cancellationToken = default);
    Task<CashMovementListItem> ConfirmSettlementAsync(
        Guid movementId,
        string evidenceReference,
        CancellationToken cancellationToken = default);
    Task<CashMovementListItem> RejectSettlementAsync(
        Guid movementId,
        string reason,
        CancellationToken cancellationToken = default);
}
