using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using NotaryPro.Application.Abstractions;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Hosting;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>
/// SEC-05/M9: exercises the complete HTTP restore endpoint with a valid,
/// near-limit encrypted SQLCipher backup. All content is synthetic.
/// This complements the local service round-trip (#52) and the request-size
/// rejection tests (#49/#53): it proves that a real backup survives Base64/JSON,
/// Kestrel request limits, the restore lifecycle, and authenticated retrieval.
/// </summary>
public sealed class LargeBackupRestoreHttpRoundTripTests
{
    private const string Passphrase = "SYN-M9-http-near-limit-restore-passphrase-2026";
    private const int AttachmentCount = 3;
    private const int BytesPerAttachment = 20 * 1024 * 1024;
    private const long ExportLimitBytes = 64L * 1024 * 1024;
    private const long RestoreWireLimitBytes = 90L * 1024 * 1024;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RestoreHttp_Near64MiBEncryptedBackup_RoundTripsAndServesOriginalAttachments()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-m9-http-restore-{Guid.NewGuid():N}");
        var media = Path.Combine(root, "media");
        var workspace = Path.Combine(root, "workspace");
        Directory.CreateDirectory(media);
        Directory.CreateDirectory(workspace);

        var sourceDatabasePath = Path.Combine(media, "source.db");
        var backupPath = Path.Combine(media, "office-backup.db.enc");
        var destinationDatabasePath = Path.Combine(workspace, "office.db");
        var expected = new List<(Guid Id, string LinkedId, long SizeBytes, string Sha256)>();
        Process? server = null;
        Task? stdout = null;
        Task<string>? stderr = null;

        try
        {
            // Produce a genuine SQLCipher v4 backup at ~60 MiB, just below the
            // 64 MiB export ceiling. Random bytes avoid unrealistically high
            // compression and mirror encrypted office attachments.
            using (var source = new SqliteOfficeDatabase(sourceDatabasePath, Passphrase))
            {
                await source.InitializeAsync(Ct);
                var attachments = new SqliteAttachmentRepository(source);

                for (var index = 0; index < AttachmentCount; index++)
                {
                    var content = GC.AllocateUninitializedArray<byte>(BytesPerAttachment);
                    RandomNumberGenerator.Fill(content);
                    var id = Guid.NewGuid();
                    var linkedId = $"SYN-M9-HTTP-FILE-{index + 1}";
                    var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
                    expected.Add((id, linkedId, content.LongLength, sha256));

                    await attachments.AddAsync(new AttachmentData(
                        id,
                        "file",
                        linkedId,
                        $"synthetic-http-restore-{index + 1}.bin",
                        "application/octet-stream",
                        content.LongLength,
                        sha256,
                        content,
                        1_800_000_100_000L + index),
                        Ct);

                    Array.Clear(content);
                }

                var backupInfo = await source.CreateEncryptedBackupAsync(backupPath, Ct);
                Assert.InRange(backupInfo.SizeBytes, AttachmentCount * (long)BytesPerAttachment, ExportLimitBytes);
                Assert.Equal(backupInfo.Sha256, await HashFileAsync(backupPath));
            }

            var backupSize = new FileInfo(backupPath).Length;
            var base64Length = ((backupSize + 2) / 3) * 4;
            const int jsonEnvelopeAllowance = 256;
            Assert.True(
                base64Length + jsonEnvelopeAllowance < RestoreWireLimitBytes,
                $"The Base64 JSON body ({base64Length + jsonEnvelopeAllowance} bytes) must fit the 90 MiB restore limit.");

            // Start the actual ASP.NET Core production pipeline on loopback only.
            // The target path is deliberately new, matching first-time restore.
            var repositoryRoot = FindRepositoryRoot();
            var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
            var appDll = Path.Combine(repositoryRoot, "src", "NotaryPro.Web", "bin", configuration, "net10.0", "NotaryPro.Web.dll");
            Assert.True(File.Exists(appDll), "The Web project must be built before its Kestrel integration test.");

            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                WorkingDirectory = repositoryRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(appDll);
            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["Logging__LogLevel__Default"] = "Information";
            start.Environment["COMPTA_DB_PATH"] = destinationDatabasePath;
            start.Environment["COMPTA_BACKUP_DIR"] = Path.Combine(workspace, "backups");

            server = Process.Start(start) ?? throw new InvalidOperationException("Synthetic HTTP server did not start.");
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            stdout = Task.Run(async () =>
            {
                while (await server.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
                {
                    const string marker = "Now listening on: ";
                    var markerIndex = line.IndexOf(marker, StringComparison.Ordinal);
                    if (markerIndex >= 0
                        && Uri.TryCreate(line[(markerIndex + marker.Length)..].Trim(), UriKind.Absolute, out var address))
                    {
                        listening.TrySetResult(address);
                    }
                }
            });
            stderr = server.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            var baseAddress = await listening.Task.WaitAsync(
                TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            Assert.True(
                IPAddress.TryParse(baseAddress.Host, out var ip) && IPAddress.IsLoopback(ip),
                "The integration server must bind to loopback only.");

            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler)
            {
                BaseAddress = baseAddress,
                Timeout = TimeSpan.FromMinutes(5)
            };

            // The request is an actual JSON Base64 body sent through HttpClient
            // to the production restore endpoint. JsonContent may use chunked
            // transfer when its length is not pre-buffered; Kestrel must enforce
            // the 90 MiB limit on the body while accepting this valid ~80 MiB body.
            var backupBytes = await File.ReadAllBytesAsync(backupPath, Ct);
            string backupBase64;
            try
            {
                backupBase64 = Convert.ToBase64String(backupBytes);
            }
            finally
            {
                Array.Clear(backupBytes);
            }

            using var requestContent = JsonContent.Create(new
            {
                passphrase = Passphrase,
                fileBase64 = backupBase64
            });

            using var response = await client.PostAsync("/api/backup/restore", requestContent, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var responseJson = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(Ct));
            var responseRoot = responseJson.RootElement;
            var token = responseRoot.GetProperty("token").GetString()
                ?? throw new InvalidOperationException("Restore endpoint did not return a session token.");
            var restoreInfo = responseRoot.GetProperty("restoreInfo");
            Assert.True(restoreInfo.GetProperty("sizeBytes").GetInt64() > 0);

            // The server hashes the validated staging database before it opens the
            // restored workspace. SQLite/WAL initialization may subsequently change
            // the live database file, so this response digest must be validated as a
            // well-formed SHA-256 value, not compared with the later live-file bytes.
            var restoredStagingSha256 = restoreInfo.GetProperty("sha256").GetString();
            Assert.NotNull(restoredStagingSha256);
            Assert.Matches("^[0-9a-f]{64}$", restoredStagingSha256);

            // Retrieval uses the returned session token and the real attachment
            // content endpoint, proving the whole request/restore/serve journey.
            var authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            foreach (var item in expected)
            {
                using var getRequest = new HttpRequestMessage(
                    HttpMethod.Get, $"/api/attachments/{item.Id:D}/content");
                getRequest.Headers.Authorization = authorization;

                using var attachmentResponse = await client.SendAsync(
                    getRequest,
                    HttpCompletionOption.ResponseHeadersRead,
                    Ct);
                Assert.Equal(HttpStatusCode.OK, attachmentResponse.StatusCode);

                await using var responseStream = await attachmentResponse.Content.ReadAsStreamAsync(Ct);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[128 * 1024];
                long received = 0;
                while (true)
                {
                    var count = await responseStream.ReadAsync(buffer.AsMemory(), Ct);
                    if (count == 0)
                        break;
                    received += count;
                    hash.AppendData(buffer.AsSpan(0, count));
                }

                Assert.Equal(item.SizeBytes, received);
                Assert.Equal(item.Sha256, Convert.ToHexStringLower(hash.GetHashAndReset()));
            }

            // Export the restored workspace through the production HTTP endpoint.
            // The response must be a binary file stream, not a JSON/Base64 envelope.
            using var exportRequest = new HttpRequestMessage(HttpMethod.Post, "/api/backup/export");
            exportRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var exportResponse = await client.SendAsync(
                exportRequest, HttpCompletionOption.ResponseHeadersRead, Ct);
            Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);
            Assert.Equal("application/octet-stream", exportResponse.Content.Headers.ContentType?.MediaType);

            Assert.True(exportResponse.Headers.TryGetValues("X-Backup-SHA256", out var shaValues));
            var expectedExportSha256 = Assert.Single(shaValues!);
            Assert.Matches("^[0-9a-f]{64}$", expectedExportSha256);

            Assert.True(exportResponse.Headers.TryGetValues("X-Backup-Size-Bytes", out var sizeValues));
            var expectedExportSize = long.Parse(
                Assert.Single(sizeValues!), System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(expectedExportSize, AttachmentCount * (long)BytesPerAttachment, ExportLimitBytes);
            Assert.Equal(expectedExportSize, exportResponse.Content.Headers.ContentLength ?? -1L);

            Assert.True(exportResponse.Headers.TryGetValues("X-Backup-Created-At-UTC", out var createdValues));
            Assert.True(DateTimeOffset.TryParse(
                Assert.Single(createdValues!),
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out _));

            var downloadName = (
                exportResponse.Content.Headers.ContentDisposition?.FileNameStar
                ?? exportResponse.Content.Headers.ContentDisposition?.FileName)?.Trim('"')
                ?? throw new InvalidOperationException("Streaming export did not provide a download filename.");
            Assert.Matches("^comptaopn-[0-9]{8}-[0-9]{6}-[0-9]{3}[.]db[.]enc$", downloadName);
            Assert.Equal(downloadName, Path.GetFileName(downloadName));

            var exportedBackupPath = Path.Combine(media, downloadName);
            long downloadedBytes = 0;
            using var exportHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var exportBuffer = new byte[128 * 1024];
            await using (var destination = new FileStream(
                exportedBackupPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                exportBuffer.Length,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var sourceStream = await exportResponse.Content.ReadAsStreamAsync(Ct))
            {
                while (true)
                {
                    var count = await sourceStream.ReadAsync(exportBuffer.AsMemory(), Ct);
                    if (count == 0)
                        break;
                    downloadedBytes += count;
                    exportHash.AppendData(exportBuffer.AsSpan(0, count));
                    await destination.WriteAsync(exportBuffer.AsMemory(0, count), Ct);
                }

                await destination.FlushAsync(Ct);
            }

            Assert.Equal(expectedExportSize, downloadedBytes);
            Assert.Equal(expectedExportSha256, Convert.ToHexStringLower(exportHash.GetHashAndReset()));

            // Reopen the streamed download as SQLCipher and verify both integrity
            // and the three original attachment records, not only the HTTP headers.
            using (var exportedConnection = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabaseReadOnly(
                exportedBackupPath, Passphrase))
            {
                using var integrityCommand = exportedConnection.CreateCommand();
                integrityCommand.CommandText = "PRAGMA integrity_check;";
                Assert.Equal("ok", Convert.ToString(
                    integrityCommand.ExecuteScalar(),
                    System.Globalization.CultureInfo.InvariantCulture));

                using var attachmentCountCommand = exportedConnection.CreateCommand();
                attachmentCountCommand.CommandText = "SELECT count(*) FROM attachments;";
                Assert.Equal(
                    AttachmentCount,
                    Convert.ToInt32(
                        attachmentCountCommand.ExecuteScalar(),
                        System.Globalization.CultureInfo.InvariantCulture));
            }

            Assert.True(File.Exists(destinationDatabasePath));
            Assert.True(new FileInfo(destinationDatabasePath).Length > backupSize / 2);
        }
        finally
        {
            if (server is not null)
            {
                if (!server.HasExited)
                    server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync(CancellationToken.None);
                if (stdout is not null)
                    await stdout;
                if (stderr is not null)
                    _ = await stderr;
                server.Dispose();
            }

            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A crashed native SQLite handle must not make test cleanup mask
                // the primary assertion; the runner's temp directory is ephemeral.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(), Ct);
            if (count == 0)
                break;
            hash.AppendData(buffer.AsSpan(0, count));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "src", "NotaryPro.Web")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the SDC-OPN repository root.");
    }
}
