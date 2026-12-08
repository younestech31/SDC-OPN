using System.Security.Cryptography;
using System.Text;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Infrastructure;

/// <summary>
/// SEC-06: attachment validation controls (API/workflow layer) and encrypted
/// storage round-trip — content inside the database, so backup/restore carries
/// attachments automatically (schema v20).
/// </summary>
public sealed class AttachmentSystemTests
{
    private const string Key = "Synthetic-Only-Attachments-Key-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static readonly byte[] SamplePdf = Encoding.ASCII.GetBytes("%PDF-1.7\nsynthetic-notary-attachment\n%%EOF");

    // --- Validator (API-layer controls) ---

    [Fact]
    public void Validator_AcceptsValidPdf_AndComputesSha256()
    {
        var validated = AttachmentValidator.Validate(
            "file",
            "SYN-FILE-001",
            "عقد-البيع.pdf",
            "application/pdf",
            Convert.ToBase64String(SamplePdf));

        Assert.Equal("عقد-البيع.pdf", validated.FileName);
        Assert.Equal("application/pdf", validated.ContentType);
        Assert.Equal(SamplePdf.Length, validated.SizeBytes);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(SamplePdf)), validated.Sha256);
    }

    [Fact]
    public void Validator_SanitizesFileName_TakingLastSegmentAndStrippingTraversal()
    {
        Assert.Equal("passwd", AttachmentValidator.SanitizeFileName("../../etc/passwd"));
        Assert.Equal("report.pdf", AttachmentValidator.SanitizeFileName(@"C:\Users\ops\report.pdf"));
        Assert.Equal("attachment", AttachmentValidator.SanitizeFileName("   "));
        Assert.Equal("attachment", AttachmentValidator.SanitizeFileName(null));
        Assert.Equal("attachment", AttachmentValidator.SanitizeFileName("..."));
        Assert.Equal("file.hidden.png", AttachmentValidator.SanitizeFileName(".hidden.png"));
        Assert.DoesNotContain("/", AttachmentValidator.SanitizeFileName("a/b/c.png"));
        Assert.DoesNotContain("\\", AttachmentValidator.SanitizeFileName(@"a\b\c.png"));
        var withoutControlChars = AttachmentValidator.SanitizeFileName("bad\u0000name.pdf");
        Assert.Equal("badname.pdf", withoutControlChars);
        Assert.DoesNotContain(withoutControlChars, ch => char.IsControl(ch));
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("application/x-msdownload")]
    [InlineData("application/zip")]
    [InlineData("")]
    [InlineData(null)]
    public void Validator_RejectsNonWhitelistedContentTypes(string? contentType)
    {
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate("file", "SYN-FILE-001", "x.pdf", contentType, Convert.ToBase64String(SamplePdf)));
    }

    [Fact]
    public void Validator_RejectsMagicByteMismatch()
    {
        // Declared PNG but the bytes are a PDF — type spoofing must fail.
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate(
                "file", "SYN-FILE-001", "fake.png", "image/png", Convert.ToBase64String(SamplePdf)));
    }

    [Theory]
    [InlineData("not-a-linked-type")]
    [InlineData("")]
    [InlineData(null)]
    public void Validator_RejectsUnknownLinkedTypes(string? linkedType)
    {
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate(
                linkedType, "SYN-FILE-001", "x.pdf", "application/pdf", Convert.ToBase64String(SamplePdf)));
    }

    [Fact]
    public void Validator_RejectsEmptyOrMalformedBase64_AndOversizeContent()
    {
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate("file", "SYN-FILE-001", "x.pdf", "application/pdf", string.Empty));
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate("file", "SYN-FILE-001", "x.pdf", "application/pdf", "not-base64!!"));

        // One byte above the 25 MB limit.
        var oversize = new byte[AttachmentValidator.MaxSizeBytes + 1];
        oversize[0] = (byte)'%';
        oversize[1] = (byte)'P';
        oversize[2] = (byte)'D';
        oversize[3] = (byte)'F';
        oversize[4] = (byte)'-';
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate(
                "file", "SYN-FILE-001", "big.pdf", "application/pdf", Convert.ToBase64String(oversize)));
    }

    [Fact]
    public void Validator_RejectsControlCharactersInLinkedId()
    {
        Assert.Throws<ArgumentException>(() =>
            AttachmentValidator.Validate(
                "file", "SYN\u0007FILE", "x.pdf", "application/pdf", Convert.ToBase64String(SamplePdf)));
    }

    // --- Storage round-trip inside the encrypted database ---

    [Fact]
    public async Task Attachment_RoundTrip_ListWithoutContent_AndDelete()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sdcopn-attachments-{Guid.NewGuid():N}.db");
        try
        {
            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(CancellationToken);

                var repository = new SqliteAttachmentRepository(database);
                var id = Guid.NewGuid();
                var now = 1_800_000_000_000L;
                var data = new AttachmentData(
                    id,
                    "file",
                    "SYN-FILE-001",
                    "contract.pdf",
                    "application/pdf",
                    SamplePdf.Length,
                    Convert.ToHexStringLower(SHA256.HashData(SamplePdf)),
                    SamplePdf,
                    now);

                await repository.AddAsync(data, CancellationToken);

                var loaded = await repository.GetByIdAsync(id, CancellationToken);
                Assert.NotNull(loaded);
                Assert.Equal("contract.pdf", loaded.FileName);
                Assert.Equal(SamplePdf.Length, loaded.SizeBytes);
                Assert.Equal(data.Sha256, loaded.Sha256);
                Assert.Equal(SamplePdf, loaded.Content);

                var listed = await repository.ListByLinkAsync("file", "SYN-FILE-001", CancellationToken);
                var single = Assert.Single(listed);
                Assert.Equal(id, single.Id);
                Assert.Empty(single.Content); // metadata-only listing

                // Wrong link → nothing.
                Assert.Empty(await repository.ListByLinkAsync("file", "SYN-OTHER", CancellationToken));
                Assert.Empty(await repository.ListByLinkAsync("party", "SYN-FILE-001", CancellationToken));

                Assert.True(await repository.DeleteAsync(id, CancellationToken));
                Assert.False(await repository.DeleteAsync(id, CancellationToken));
                Assert.Null(await repository.GetByIdAsync(id, CancellationToken));
            }

            // The content lives in the encrypted file — no plaintext copy on disk beside it.
            var bytes = await File.ReadAllBytesAsync(path, CancellationToken);
            Assert.False(bytes.AsSpan().StartsWith("SQLite format 3"u8));
            Assert.DoesNotContain(SamplePdf, bytes);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task Attachment_BackupRestore_PreservesBytesMetadataAndSnapshotIsolation()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-attachment-backup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var sourcePath = Path.Combine(root, "source.db");
        var backupPath = Path.Combine(root, "backup.db");
        var restorePath = Path.Combine(root, "restored.db");
        var id = Guid.NewGuid();
        var laterId = Guid.NewGuid();
        var digest = Convert.ToHexStringLower(SHA256.HashData(SamplePdf));
        try
        {
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(source);
                await repository.AddAsync(new AttachmentData(
                    id, "file", "SYN-FILE-BACKUP", "SYN-contract.pdf", "application/pdf",
                    SamplePdf.Length, digest, SamplePdf, 1_800_000_000_000L), CancellationToken);
                await source.CreateEncryptedBackupAsync(backupPath, CancellationToken);

                // Changes after the snapshot must not appear in the restored copy.
                Assert.True(await repository.DeleteAsync(id, CancellationToken));
                await repository.AddAsync(new AttachmentData(
                    laterId, "file", "SYN-FILE-BACKUP", "SYN-later.pdf", "application/pdf",
                    SamplePdf.Length, digest, SamplePdf, 1_800_000_000_001L), CancellationToken);
            }

            var backupBytes = await File.ReadAllBytesAsync(backupPath, CancellationToken);
            Assert.False(backupBytes.AsSpan().StartsWith("SQLite format 3"u8));
            Assert.DoesNotContain(SamplePdf, backupBytes);
            Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
                SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(backupPath, "SYN-incorrect-backup-key"));
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));

            await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(backupPath, restorePath, Key, CancellationToken);
            using (var restored = new SqliteOfficeDatabase(restorePath, Key))
            {
                await restored.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(restored);
                var attachment = await repository.GetByIdAsync(id, CancellationToken);
                Assert.NotNull(attachment);
                Assert.Equal("file", attachment.LinkedType);
                Assert.Equal("SYN-FILE-BACKUP", attachment.LinkedId);
                Assert.Equal("SYN-contract.pdf", attachment.FileName);
                Assert.Equal("application/pdf", attachment.ContentType);
                Assert.Equal(SamplePdf.Length, attachment.SizeBytes);
                Assert.Equal(digest, attachment.Sha256);
                Assert.Equal(digest, Convert.ToHexStringLower(SHA256.HashData(attachment.Content)));
                Assert.Equal(SamplePdf, attachment.Content);
                Assert.Null(await repository.GetByIdAsync(laterId, CancellationToken));
                Assert.Equal(id, Assert.Single(await repository.ListByLinkAsync("file", "SYN-FILE-BACKUP", CancellationToken)).Id);
            }
            using (var current = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await current.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(current);
                Assert.Null(await repository.GetByIdAsync(id, CancellationToken));
                Assert.NotNull(await repository.GetByIdAsync(laterId, CancellationToken));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task NearLimitBackup_RestoresRealEncryptedAttachmentBytesAndHash()
    {
        const int payloadBytesPerAttachment = 20 * 1024 * 1024;
        const int attachmentCount = 3;
        const long totalPayloadBytes = (long)payloadBytesPerAttachment * attachmentCount;
        const long maximumBackupBytes = 64L * 1024 * 1024;
        var root = Path.Combine(Path.GetTempPath(), $"SYN-large-backup-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var sourcePath = Path.Combine(root, "source.db");
        var backupPath = Path.Combine(root, "backup.db");
        var restoredPath = Path.Combine(root, "restored.db");
        var payloads = new List<(Guid Id, byte[] Content, string Digest)>();

        try
        {
            using (var source = new SqliteOfficeDatabase(sourcePath, Key))
            {
                await source.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(source);

                // Each attachment remains below the product's 25 MiB per-file
                // limit; together they make a realistic ~60 MiB encrypted database.
                for (var index = 0; index < attachmentCount; index++)
                {
                    var content = GC.AllocateUninitializedArray<byte>(payloadBytesPerAttachment);
                    RandomNumberGenerator.Fill(content);
                    var digest = Convert.ToHexStringLower(SHA256.HashData(content));
                    var id = Guid.NewGuid();
                    payloads.Add((id, content, digest));

                    await repository.AddAsync(new AttachmentData(
                        id,
                        "file",
                        $"SYN-LARGE-RESTORE-FILE-{index + 1}",
                        $"SYN-large-evidence-{index + 1}.bin",
                        "application/octet-stream",
                        content.LongLength,
                        digest,
                        content,
                        1_800_000_000_100L + index),
                        CancellationToken);
                }

                await source.CreateEncryptedBackupAsync(
                    backupPath,
                    CancellationToken,
                    maximumSizeBytes: maximumBackupBytes);
            }

            var backupLength = new FileInfo(backupPath).Length;
            Assert.InRange(backupLength, totalPayloadBytes, maximumBackupBytes);
            Assert.False(File.Exists(backupPath + "-wal"));
            Assert.False(File.Exists(backupPath + "-shm"));

            var restoredInfo = await SqliteBackupRestoreService.RestoreEncryptedBackupAsync(
                backupPath,
                restoredPath,
                Key,
                CancellationToken);
            Assert.Equal(restoredPath, restoredInfo.DatabasePath);
            Assert.Equal(backupLength, restoredInfo.SizeBytes);

            using (var restored = new SqliteOfficeDatabase(restoredPath, Key))
            {
                await restored.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(restored);

                foreach (var payload in payloads)
                {
                    var attachment = await repository.GetByIdAsync(payload.Id, CancellationToken);

                    Assert.NotNull(attachment);
                    Assert.Equal(payloadBytesPerAttachment, attachment.SizeBytes);
                    Assert.Equal(payload.Digest, attachment.Sha256);
                    Assert.Equal(payload.Digest, Convert.ToHexStringLower(SHA256.HashData(attachment.Content)));
                    Assert.Equal(payload.Content, attachment.Content);
                }
            }
        }
        finally
        {
            foreach (var payload in payloads)
                Array.Clear(payload.Content);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Attachment_IdentityAndContent_AreImmutableViaDatabaseTrigger()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sdcopn-attachments-{Guid.NewGuid():N}.db");
        var id = Guid.NewGuid();
        try
        {
            using (var database = new SqliteOfficeDatabase(path, Key))
            {
                await database.InitializeAsync(CancellationToken);
                var repository = new SqliteAttachmentRepository(database);
                await repository.AddAsync(
                    new AttachmentData(
                        id, "file", "SYN-FILE-002", "a.pdf", "application/pdf",
                        SamplePdf.Length, Convert.ToHexStringLower(SHA256.HashData(SamplePdf)),
                        SamplePdf, 1_800_000_000_000L),
                    CancellationToken);
            }

            using var connection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(path, Key);
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE attachments SET linked_id = 'SYN-TAMPERED' WHERE id = $id;";
            // Bind the Guid itself so the parameter uses the same canonical TEXT
            // form EF stored (string formatting may differ in case).
            command.Parameters.AddWithValue("$id", id);
            var ex = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQuery());
            Assert.Contains("immutable", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
