using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace.Models;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace;

public sealed class OfficeWorkspaceService(
    IOfficeFileRepository officeFiles,
    ICashMovementRepository movements,
    IClock clock) : IOfficeWorkspaceService
{
    public async Task<IReadOnlyList<OfficeFileListItem>> GetFilesAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await officeFiles.ListAsync(cancellationToken);
        return entities.Select(ToListItem).ToArray();
    }

    public async Task<IReadOnlyList<CashMovementListItem>> GetRecentMovementsAsync(
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(take), "The requested page size must be between 1 and 500.");

        var files = await officeFiles.ListAsync(cancellationToken);
        var fileReferences = files.ToDictionary(file => file.Id, file => file.Reference);
        var rows = await movements.ListRecentAsync(take, cancellationToken);
        return rows.Select(movement => ToListItem(
            movement,
            fileReferences.GetValueOrDefault(movement.OfficeFileId, "ملف غير معروف"))).ToArray();
    }

    public async Task<OfficeDashboardSnapshot> GetDashboardAsync(
        CancellationToken cancellationToken = default)
    {
        var files = await officeFiles.ListAsync(cancellationToken);
        var localNow = TimeZoneInfo.ConvertTime(clock.UtcNow, TimeZoneInfo.Local);
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var totalMovements = await movements.CountAsync(cancellationToken);
        var movementsToday = await movements.CountOnDateAsync(today, cancellationToken);

        return new OfficeDashboardSnapshot(
            files.Count,
            files.Count(file => file.Status == OfficeFileStatus.Open),
            totalMovements,
            movementsToday);
    }

    public async Task<OfficeFileListItem> CreateFileAsync(
        CreateOfficeFileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var entity = OfficeFile.Create(request.Reference, request.Title, request.OpenedOn, clock.UtcNow);
        await officeFiles.AddAsync(entity, cancellationToken);
        return ToListItem(entity);
    }

    public async Task<OfficeFileListItem> CloseFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default)
    {
        var entity = await GetRequiredFileAsync(officeFileId, cancellationToken);
        entity.Close();
        await officeFiles.UpdateAsync(entity, cancellationToken);
        return ToListItem(entity);
    }

    public async Task<OfficeFileListItem> ArchiveFileAsync(
        Guid officeFileId,
        CancellationToken cancellationToken = default)
    {
        var entity = await GetRequiredFileAsync(officeFileId, cancellationToken);
        entity.Archive();
        await officeFiles.UpdateAsync(entity, cancellationToken);
        return ToListItem(entity);
    }

    public async Task<CashMovementListItem> RegisterMovementAsync(
        RegisterCashMovementRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var officeFile = await GetRequiredFileAsync(request.OfficeFileId, cancellationToken);
        var amount = Money.FromDinars(request.AmountInDinars);
        var movement = CashMovement.Create(
            request.OfficeFileId, request.Kind, request.PaymentMethod, request.FundPool, amount,
            request.OccurredOn, request.Reference, request.Notes, clock.UtcNow);
        await movements.AddAsync(movement, cancellationToken);
        return ToListItem(movement, officeFile.Reference);
    }

    public async Task<CashMovementListItem> ConfirmSettlementAsync(
        Guid movementId,
        string evidenceReference,
        CancellationToken cancellationToken = default)
    {
        var movement = await GetRequiredMovementAsync(movementId, cancellationToken);
        var file = await GetRequiredFileAsync(movement.OfficeFileId, cancellationToken);
        movement.ConfirmSettlement(evidenceReference, clock.UtcNow);
        await movements.UpdateAsync(movement, cancellationToken);
        return ToListItem(movement, file.Reference);
    }

    public async Task<CashMovementListItem> RejectSettlementAsync(
        Guid movementId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var movement = await GetRequiredMovementAsync(movementId, cancellationToken);
        var file = await GetRequiredFileAsync(movement.OfficeFileId, cancellationToken);
        movement.RejectSettlement(reason, clock.UtcNow);
        await movements.UpdateAsync(movement, cancellationToken);
        return ToListItem(movement, file.Reference);
    }

    private async Task<CashMovement> GetRequiredMovementAsync(Guid movementId, CancellationToken cancellationToken)
    {
        if (movementId == Guid.Empty)
            throw new ArgumentException("A valid movement identifier is required.", nameof(movementId));

        var movement = await movements.GetByIdAsync(movementId, cancellationToken);
        return movement ?? throw new KeyNotFoundException($"Cash movement '{movementId}' was not found.");
    }

    private async Task<OfficeFile> GetRequiredFileAsync(Guid officeFileId, CancellationToken cancellationToken)
    {
        if (officeFileId == Guid.Empty)
            throw new ArgumentException("A valid office file identifier is required.", nameof(officeFileId));

        var entity = await officeFiles.GetByIdAsync(officeFileId, cancellationToken);
        return entity ?? throw new OfficeFileNotFoundException(officeFileId);
    }

    private static OfficeFileListItem ToListItem(OfficeFile officeFile) =>
        new(officeFile.Id, officeFile.Reference, officeFile.Title, officeFile.OpenedOn, officeFile.Status);

    private static CashMovementListItem ToListItem(CashMovement movement, string officeFileReference) =>
        new(
            movement.Id, movement.OfficeFileId, officeFileReference, movement.Kind, movement.PaymentMethod,
            movement.FundPool,
            movement.Amount, movement.OccurredOn, movement.Reference, movement.Notes,
            movement.SettlementStatus, movement.SettlementNote, movement.SettledAtUtc, movement.RecordedAtUtc);
}
