using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Infrastructure.Persistence;

namespace NotaryPro.Domain.Tests.Infrastructure;

public sealed class PartyFileRoleTests
{
    private const string Key = "Synthetic-Only-Party-File-Roles-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameParty_CanHoldMultipleRolesAcrossMultipleOfficeFiles()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var partyRepository = new SqliteSdcClientSubledgerRepository(database);
            var roleRepository = new SqlitePartyFileRoleRepository(database);
            var service = new PartyFileRoleService(roleRepository, clock);
            var files = new SqliteOfficeFileRepository(database);

            var party = Party.Create("Synthetic Multi-role Party", PartyType.Individual, null, clock.UtcNow);
            await partyRepository.AddPartyAsync(party, CancellationToken);

            var fileA = OfficeFile.Create("SYN-ROLE-FILE-A", "Synthetic file A", new DateOnly(2026, 12, 2), clock.UtcNow);
            var fileB = OfficeFile.Create("SYN-ROLE-FILE-B", "Synthetic file B", new DateOnly(2026, 12, 2), clock.UtcNow);
            await files.AddAsync(fileA, CancellationToken);
            await files.AddAsync(fileB, CancellationToken);

            await service.AddRoleAsync(party.Id, fileA.Id, PartyFileRoleType.Client, CancellationToken);
            await service.AddRoleAsync(party.Id, fileA.Id, PartyFileRoleType.RightsHolder, CancellationToken);
            await service.AddRoleAsync(party.Id, fileB.Id, PartyFileRoleType.Depositor, CancellationToken);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.AddRoleAsync(party.Id, fileA.Id, PartyFileRoleType.Client, CancellationToken));

            var fileARoles = await service.ListByFileAsync(fileA.Id, CancellationToken);
            var partyRoles = await roleRepository.ListByPartyAsync(party.Id, CancellationToken);
            Assert.Equal(2, fileARoles.Count);
            Assert.Equal(3, partyRoles.Count);
            Assert.Contains(fileARoles, role => role.Role == PartyFileRoleType.Client);
            Assert.Contains(fileARoles, role => role.Role == PartyFileRoleType.RightsHolder);
            Assert.Contains(partyRoles, role => role.OfficeFileId == fileB.Id && role.Role == PartyFileRoleType.Depositor);
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    [Fact]
    public async Task PartyFileRole_RejectsUnknownPartyOrOfficeFile()
    {
        var path = NewDatabasePath();
        try
        {
            using var database = new SqliteOfficeDatabase(path, Key);
            await database.InitializeAsync(CancellationToken);
            var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
            var service = new PartyFileRoleService(new SqlitePartyFileRoleRepository(database), clock);

            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.AddRoleAsync(Guid.NewGuid(), Guid.NewGuid(), PartyFileRoleType.Client, CancellationToken));
        }
        finally
        {
            DeleteDatabaseFiles(path);
        }
    }

    private static string NewDatabasePath() =>
        Path.Combine(Path.GetTempPath(), "ComptaOPN-PartyFileRole-Tests", Guid.NewGuid().ToString("N"), "office.db");

    private static void DeleteDatabaseFiles(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file))
                File.Delete(file);
        }

        Directory.Delete(directory, recursive: false);
        var parent = Path.GetDirectoryName(directory);
        if (!string.IsNullOrWhiteSpace(parent)
            && Directory.Exists(parent)
            && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
