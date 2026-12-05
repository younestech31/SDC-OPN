using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Infrastructure.InMemory;

namespace NotaryPro.Domain.Tests.Application;

public sealed class OfficeWorkspaceServiceTests
{
    [Fact]
    public async Task CreateFile_RejectsDuplicateReferencesIgnoringCase()
    {
        var service = CreateService();
        var request = new CreateOfficeFileRequest("CASE-001", "ملف تجريبي", new DateOnly(2026, 12, 2));
        await service.CreateFileAsync(request, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<DuplicateOfficeFileReferenceException>(
            () => service.CreateFileAsync(request with { Reference = "case-001" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RegisterMovement_RequiresAnExistingFile()
    {
        var service = CreateService();
        await Assert.ThrowsAsync<OfficeFileNotFoundException>(() =>
            service.RegisterMovementAsync(new RegisterCashMovementRequest(
                Guid.NewGuid(), MovementKind.Receipt, PaymentMethod.Cash, FundPool.Office, 100m,
                new DateOnly(2026, 12, 2), null, null), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RegisterMovement_StoresTheAmountAsCentimes()
    {
        var service = CreateService();
        var file = await service.CreateFileAsync(
            new CreateOfficeFileRequest("CASE-002", "ملف تجريبي", new DateOnly(2026, 12, 2)), TestContext.Current.CancellationToken);
        var movement = await service.RegisterMovementAsync(
            new RegisterCashMovementRequest(file.Id, MovementKind.Expense, PaymentMethod.Cash, FundPool.ThirdParty,
                1250.50m, new DateOnly(2026, 12, 2), "DOC-001", null), TestContext.Current.CancellationToken);

        Assert.Equal(125050, movement.Amount.Centimes);
        Assert.Equal(FundPool.ThirdParty, movement.FundPool);
        Assert.False(movement.IsSettlementConfirmed);
        Assert.Equal(MovementSettlementStatus.Pending, movement.SettlementStatus);
    }

    [Fact]
    public async Task ConfirmSettlement_StoresTheManualEvidenceReference()
    {
        var clock = new FixedClock(DateTimeOffset.Parse("2026-12-02T12:00:00Z"));
        var fileRepository = new InMemoryOfficeFileRepository();
        var movementRepository = new InMemoryCashMovementRepository();
        var service = new OfficeWorkspaceService(fileRepository, movementRepository, clock);
        var file = await service.CreateFileAsync(
            new CreateOfficeFileRequest("CASE-SETTLE", "ملف تسوية تجريبي", new DateOnly(2026, 12, 2)), TestContext.Current.CancellationToken);
        var movement = await service.RegisterMovementAsync(
            new RegisterCashMovementRequest(
                file.Id, MovementKind.Receipt, PaymentMethod.Cheque, FundPool.ThirdParty,
                1000m, new DateOnly(2026, 12, 2), "CHEQUE-100", null), TestContext.Current.CancellationToken);

        var confirmed = await service.ConfirmSettlementAsync(movement.Id, "BANK-DEP-100", TestContext.Current.CancellationToken);

        Assert.Equal(MovementSettlementStatus.Confirmed, confirmed.SettlementStatus);
        Assert.Equal("BANK-DEP-100", confirmed.SettlementNote);
        Assert.True(confirmed.IsSettlementConfirmed);
    }

    [Fact]
    public async Task AddParty_AssociatesPartyWithAnExistingFile()
    {
        var clock = new FixedClock(DateTimeOffset.Parse("2026-12-02T12:00:00Z"));
        var files = new InMemoryOfficeFileRepository();
        var partyRepository = new InMemoryOfficePartyRepository();
        var workspace = new OfficeWorkspaceService(files, new InMemoryCashMovementRepository(), clock);
        var partyService = new OfficePartyService(files, partyRepository, clock);
        var file = await workspace.CreateFileAsync(
            new CreateOfficeFileRequest("CASE-003", "ملف بيع تجريبي", new DateOnly(2026, 12, 2)), TestContext.Current.CancellationToken);

        var party = await partyService.AddPartyAsync(
            new AddOfficePartyRequest(file.Id, "مشتري تجريبي", OfficePartyRole.Buyer), TestContext.Current.CancellationToken);

        Assert.Equal(file.Id, party.OfficeFileId);
        Assert.Equal("مشتري تجريبي", party.FullName);
        Assert.Equal(OfficePartyRole.Buyer, party.Role);
        Assert.Single(await partyService.GetPartiesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddParty_RejectsUnknownFile()
    {
        var files = new InMemoryOfficeFileRepository();
        var partyService = new OfficePartyService(
            files, new InMemoryOfficePartyRepository(),
            new FixedClock(DateTimeOffset.Parse("2026-12-02T12:00:00Z")));

        await Assert.ThrowsAsync<OfficeFileNotFoundException>(() =>
            partyService.AddPartyAsync(
                new AddOfficePartyRequest(Guid.NewGuid(), "طرف تجريبي", OfficePartyRole.Other), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CloseFile_ChangesAnOpenFileToClosed()
    {
        var service = CreateService();
        var file = await service.CreateFileAsync(
            new CreateOfficeFileRequest("CASE-CLOSE", "ملف تجريبي", new DateOnly(2026, 12, 2)), TestContext.Current.CancellationToken);

        var closed = await service.CloseFileAsync(file.Id, TestContext.Current.CancellationToken);

        Assert.Equal(NotaryPro.Domain.Files.OfficeFileStatus.Closed, closed.Status);
    }

    [Fact]
    public async Task ArchiveFile_RequiresClosingTheFileFirst()
    {
        var service = CreateService();
        var file = await service.CreateFileAsync(
            new CreateOfficeFileRequest("CASE-ARCHIVE", "ملف تجريبي", new DateOnly(2026, 12, 2)), TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ArchiveFileAsync(file.Id, TestContext.Current.CancellationToken));

        await service.CloseFileAsync(file.Id, TestContext.Current.CancellationToken);
        var archived = await service.ArchiveFileAsync(file.Id, TestContext.Current.CancellationToken);
        Assert.Equal(NotaryPro.Domain.Files.OfficeFileStatus.Archived, archived.Status);
    }

    private static IOfficeWorkspaceService CreateService()
    {
        var clock = new FixedClock(DateTimeOffset.Parse("2026-12-02T12:00:00Z"));
        return new OfficeWorkspaceService(
            new InMemoryOfficeFileRepository(),
            new InMemoryCashMovementRepository(),
            clock);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
