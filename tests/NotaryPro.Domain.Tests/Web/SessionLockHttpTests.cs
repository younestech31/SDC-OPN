using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Web;

/// <summary>Actual Kestrel process, loopback only, isolated synthetic database.</summary>
public sealed class SessionLockHttpTests
{
    private const string Passphrase = "SYN-http-lock-passphrase-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lock_RequiresCurrentSession_AndCannotRevokeANewerSession()
    {
        var root = Path.Combine(Path.GetTempPath(), $"SYN-lock-http-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Process? server = null;
        Task? stdout = null;
        Task<string>? stderr = null;
        try
        {
            var repo = FindRepositoryRoot();
            var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
            var appDll = Path.Combine(repo, "src", "NotaryPro.Web", "bin", configuration, "net10.0", "NotaryPro.Web.dll");
            Assert.True(File.Exists(appDll), "The Web project must be built before its HTTP integration test.");
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                WorkingDirectory = repo,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(appDll);
            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["Logging__LogLevel__Default"] = "Information";
            start.Environment["COMPTA_DB_PATH"] = Path.Combine(root, "office.db");
            start.Environment["COMPTA_BACKUP_DIR"] = Path.Combine(root, "backups");
            server = Process.Start(start) ?? throw new InvalidOperationException("Synthetic HTTP server did not start.");
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            stdout = Task.Run(async () =>
            {
                while (await server.StandardOutput.ReadLineAsync() is { } line)
                {
                    const string marker = "Now listening on: ";
                    var index = line.IndexOf(marker, StringComparison.Ordinal);
                    if (index >= 0 && Uri.TryCreate(line[(index + marker.Length)..].Trim(), UriKind.Absolute, out var address))
                        listening.TrySetResult(address);
                }
            });
            stderr = server.StandardError.ReadToEndAsync(); // drain; never log input or process output
            var address = await listening.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assert.True(IPAddress.TryParse(address.Host, out var ip) && IPAddress.IsLoopback(ip));
            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };

            using var init = await client.PostAsJsonAsync("/api/auth/init", new { passphrase = Passphrase }, Ct);
            Assert.Equal(HttpStatusCode.OK, init.StatusCode);
            using var initialized = JsonDocument.Parse(await init.Content.ReadAsStringAsync(Ct));
            var first = initialized.RootElement.GetProperty("token").GetString()!;

            // SEC-02: every authenticated POST route must reject missing and
            // forged bearer tokens before its handler can mutate the workspace.
            // Empty synthetic JSON bodies keep validation intentionally incomplete.
            // Missing/forged tokens must stop at the auth filter; the valid token
            // must pass that filter (the disposable test DB may receive harmless
            // validation failures or route-local synthetic state only).
            var protectedPostRoutes = new[]
            {
                "/backup/export",
                "/workspace/seed-synthetic",
                "/settings/office-profile",
                "/notifications/refresh",
                "/notifications/{id:guid}/read",
                "/notifications/read-all",
                "/templates",
                "/templates/{id:guid}/versions",
                "/templates/versions/{versionId:guid}/approve",
                "/templates/{id:guid}/render",
                "/documents/preview",
                "/documents/issue",
                "/documents/{id:guid}/revise",
                "/attachments",
                "/ledger/entries",
                "/ledger/entries/{entryId}/post",
                "/reconciliation/statements",
                "/reconciliation/statements/{statementId}/lines",
                "/reconciliation/lines/{statementLineId}/match",
                "/parties",
                "/party-file-roles",
                "/subledger/entries",
                "/subledger/entries/{originalEntryId}/reverse",
                "/subledger/holds",
                "/subledger/holds/{holdId}/release",
                "/loan-cheques",
                "/loan-cheques/{chequeId}/events",
                "/deposits",
                "/deposits/{depositId}/verify-tax",
                "/deposits/{depositId}/prepare-settlement",
                "/settlement-cheques/{chequeId}/events",
                "/promoter/eligibility",
                "/promoter/batches",
                "/promoter/batches/{batchId}/review-line",
                "/promoter/batches/{batchId}/approve",
                "/promoter/batches/{batchId}/cancel",
                "/promoter/batches/{batchId}/issue-cheque",
                "/promoter/cheques/{chequeId}/events",
                "/files",
                "/files/{fileId}/status",
                "/movements",
                "/movements/{movementId}/settle",
                "/legacy-parties"
            };

            Assert.Equal(43, protectedPostRoutes.Length);
            foreach (var routeTemplate in protectedPostRoutes)
            {
                var route = Regex.Replace(
                    routeTemplate,
                    @"\{[A-Za-z][A-Za-z0-9]*(?::guid)?\}",
                    _ => Guid.NewGuid().ToString("D"));
                using var anonymousPost = await SendProtectedAsync(
                    client, HttpMethod.Post, $"/api{route}", null, new { });
                Assert.Equal(
                    HttpStatusCode.Unauthorized,
                    anonymousPost.StatusCode);

                using var forgedPost = await SendProtectedAsync(
                    client, HttpMethod.Post, $"/api{route}", new string('f', 64), new { });
                Assert.Equal(
                    HttpStatusCode.Unauthorized,
                    forgedPost.StatusCode);
                using var validSessionPost = await SendProtectedAsync(
                    client, HttpMethod.Post, $"/api{route}", first, new { });
                Assert.NotEqual(
                    HttpStatusCode.Unauthorized,
                    validSessionPost.StatusCode);
            }

            // Synthetic UAT data must be unavailable in Production even to a
            // valid session: it would otherwise add demo OPN/SDC records.
            using var productionSyntheticSeed = await SendProtectedAsync(
                client, HttpMethod.Post, "/api/workspace/seed-synthetic", first);
            Assert.Equal(HttpStatusCode.NotFound, productionSyntheticSeed.StatusCode);

            // Exercise the real protected group, not just the lock endpoint:
            // session-bound injection, regular mutation/audit, and backup export.
            using var anonymousWorkspace = await client.GetAsync("/api/workspace", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousWorkspace.StatusCode);

            using var forgedWorkspace = await SendWorkspaceAsync(client, new string('c', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, forgedWorkspace.StatusCode);

            // FIN-R05 introduced a protected full-history endpoint. Verify that
            // it is covered by the same session gate for both treasury accounts.
            using var anonymousLedger = await client.GetAsync("/api/ledger/entries?accountCode=OPN", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousLedger.StatusCode);
            using var forgedLedger = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=OPN", new string('a', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, forgedLedger.StatusCode);
            using var opnLedger = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=OPN", first);
            Assert.Equal(HttpStatusCode.OK, opnLedger.StatusCode);
            using var opnLedgerJson = JsonDocument.Parse(await opnLedger.Content.ReadAsStringAsync(Ct));
            Assert.Equal("OPN", opnLedgerJson.RootElement.GetProperty("accountCode").GetString());
            Assert.Equal(1, opnLedgerJson.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(50, opnLedgerJson.RootElement.GetProperty("pageSize").GetInt32());
            Assert.Empty(opnLedgerJson.RootElement.GetProperty("entries").EnumerateArray());

            using var sdcLedger = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=SDC", first);
            Assert.Equal(HttpStatusCode.OK, sdcLedger.StatusCode);
            using var sdcLedgerJson = JsonDocument.Parse(await sdcLedger.Content.ReadAsStringAsync(Ct));
            Assert.Equal("SDC", sdcLedgerJson.RootElement.GetProperty("accountCode").GetString());
            Assert.Empty(sdcLedgerJson.RootElement.GetProperty("entries").EnumerateArray());

            // Cover additional protected endpoint classes: static document catalog,
            // retired 410 route, resource DELETE handlers, and file/PDF downloads.
            // Missing/forged tokens must be rejected before those handlers execute;
            // a valid token should reach the handler and produce the expected result.
            var forgedEndpointToken = new string('b', 64);
            var missingTemplateId = Guid.NewGuid();
            var missingAttachmentId = Guid.NewGuid();
            var missingDocumentId = Guid.NewGuid();

            using var anonymousDocumentCatalog = await client.GetAsync("/api/documents/catalog", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDocumentCatalog.StatusCode);
            using var forgedDocumentCatalog = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/documents/catalog", forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedDocumentCatalog.StatusCode);
            using var documentCatalog = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/documents/catalog", first);
            Assert.Equal(HttpStatusCode.OK, documentCatalog.StatusCode);

            var attachmentListPath = "/api/attachments?linkedType=file&linkedId=SYN-Kestrel-Parent";
            using var anonymousAttachmentList = await client.GetAsync(attachmentListPath, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousAttachmentList.StatusCode);
            using var forgedAttachmentList = await SendProtectedAsync(
                client, HttpMethod.Get, attachmentListPath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedAttachmentList.StatusCode);
            using var attachmentList = await SendProtectedAsync(
                client, HttpMethod.Get, attachmentListPath, first);
            Assert.Equal(HttpStatusCode.OK, attachmentList.StatusCode);

            var attachmentContentPath = $"/api/attachments/{missingAttachmentId:D}/content";
            using var anonymousAttachmentContent = await client.GetAsync(attachmentContentPath, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousAttachmentContent.StatusCode);
            using var forgedAttachmentContent = await SendProtectedAsync(
                client, HttpMethod.Get, attachmentContentPath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedAttachmentContent.StatusCode);
            using var missingAttachmentContent = await SendProtectedAsync(
                client, HttpMethod.Get, attachmentContentPath, first);
            Assert.Equal(HttpStatusCode.NotFound, missingAttachmentContent.StatusCode);

            var deleteAttachmentPath = $"/api/attachments/{missingAttachmentId:D}";
            using var anonymousDeleteAttachment = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteAttachmentPath, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDeleteAttachment.StatusCode);
            using var forgedDeleteAttachment = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteAttachmentPath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedDeleteAttachment.StatusCode);
            using var missingDeleteAttachment = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteAttachmentPath, first);
            Assert.Equal(HttpStatusCode.NotFound, missingDeleteAttachment.StatusCode);

            var deleteTemplatePath = $"/api/templates/{missingTemplateId:D}";
            using var anonymousDeleteTemplate = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteTemplatePath, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDeleteTemplate.StatusCode);
            using var forgedDeleteTemplate = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteTemplatePath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedDeleteTemplate.StatusCode);
            using var missingDeleteTemplate = await SendProtectedAsync(
                client, HttpMethod.Delete, deleteTemplatePath, first);
            Assert.Equal(HttpStatusCode.NotFound, missingDeleteTemplate.StatusCode);

            var documentPdfPath = $"/api/documents/{missingDocumentId:D}/pdf";
            using var anonymousDocumentPdf = await client.GetAsync(documentPdfPath, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDocumentPdf.StatusCode);
            using var forgedDocumentPdf = await SendProtectedAsync(
                client, HttpMethod.Get, documentPdfPath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedDocumentPdf.StatusCode);
            using var missingDocumentPdf = await SendProtectedAsync(
                client, HttpMethod.Get, documentPdfPath, first);
            Assert.Equal(HttpStatusCode.NotFound, missingDocumentPdf.StatusCode);

            var retiredTemplateRenderPath = $"/api/templates/{missingTemplateId:D}/render";
            using var anonymousRetiredRender = await client.PostAsync(retiredTemplateRenderPath, null, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousRetiredRender.StatusCode);
            using var forgedRetiredRender = await SendProtectedAsync(
                client, HttpMethod.Post, retiredTemplateRenderPath, forgedEndpointToken);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedRetiredRender.StatusCode);
            using var retiredRender = await SendProtectedAsync(
                client, HttpMethod.Post, retiredTemplateRenderPath, first);
            Assert.Equal(HttpStatusCode.Gone, retiredRender.StatusCode);

            using var anonymousExport = await client.PostAsync("/api/backup/export", null, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousExport.StatusCode);
            using var wrongExport = await SendProtectedAsync(client, HttpMethod.Post, "/api/backup/export", new string('a', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, wrongExport.StatusCode);
            using var export = await SendProtectedAsync(client, HttpMethod.Post, "/api/backup/export", first);
            Assert.Equal(HttpStatusCode.OK, export.StatusCode);
            Assert.Equal("application/octet-stream", export.Content.Headers.ContentType?.MediaType);
            Assert.True(export.Headers.TryGetValues("X-Backup-Size-Bytes", out var exportSizes));
            var expectedExportSize = long.Parse(
                Assert.Single(exportSizes!), System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(expectedExportSize, 4096, 64L * 1024 * 1024);
            Assert.Equal(expectedExportSize, export.Content.Headers.ContentLength ?? -1L);
            Assert.True(export.Headers.TryGetValues("X-Backup-SHA256", out var exportHashes));
            var expectedExportHash = Assert.Single(exportHashes!);
            Assert.Matches("^[0-9a-f]{64}$", expectedExportHash);

            long actualExportSize = 0;
            var exportedBackupPath = Path.Combine(root, "streamed-export.db.enc");
            using var actualExportHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var exportedFile = new FileStream(
                exportedBackupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var exportStream = await export.Content.ReadAsStreamAsync(Ct))
            {
                var exportBuffer = new byte[64 * 1024];
                while (true)
                {
                    var read = await exportStream.ReadAsync(exportBuffer.AsMemory(), Ct);
                    if (read == 0)
                        break;
                    actualExportSize += read;
                    actualExportHash.AppendData(exportBuffer.AsSpan(0, read));
                    await exportedFile.WriteAsync(exportBuffer.AsMemory(0, read), Ct);
                }
                await exportedFile.FlushAsync(Ct);
            }
            Assert.Equal(expectedExportSize, actualExportSize);
            Assert.Equal(expectedExportHash, Convert.ToHexStringLower(actualExportHash.GetHashAndReset()));

            // Restore still accepts the legacy Base64 JSON request. Materialize
            // only this small synthetic test backup after the stream has been
            // safely verified and persisted to disk.
            var backupBase64 = Convert.ToBase64String(await File.ReadAllBytesAsync(exportedBackupPath, Ct));

            var profile = new { officeName = "SYN-OFFICE", notaryName = "SYN-NOTARY", address = "SYN-ADDRESS", wilaya = "SYN", taxId = "SYN" };
            using var unauthorizedProfile = await SendProtectedAsync(client, HttpMethod.Post, "/api/settings/office-profile", null, profile);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedProfile.StatusCode);
            using var forgedProfile = await SendProtectedAsync(
                client, HttpMethod.Post, "/api/settings/office-profile", forgedEndpointToken, profile);
            Assert.Equal(HttpStatusCode.Unauthorized, forgedProfile.StatusCode);
            using var savedProfile = await SendProtectedAsync(client, HttpMethod.Post, "/api/settings/office-profile", first, profile);
            Assert.Equal(HttpStatusCode.OK, savedProfile.StatusCode);
            using var audit = await SendProtectedAsync(client, HttpMethod.Get, "/api/audit-log", first);
            Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
            using var auditJson = JsonDocument.Parse(await audit.Content.ReadAsStringAsync(Ct));
            Assert.Contains(auditJson.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("action").GetString() == "POST /api/settings/office-profile");

            // Exercise additional read-only protected route families through real Kestrel.
            // Every route must reject a missing/forged bearer token before reaching its handler.
            // A valid session must pass the gate; downstream 404/validation outcomes are
            // deliberately not treated as authentication failures for synthetic resources.
            var additionalProtectedGetPaths = new[]
            {
                "/api/settings/office-profile",
                "/api/audit-log",
                "/api/notifications?take=5",
                "/api/templates",
                $"/api/templates/{missingTemplateId:D}",
                $"/api/templates/{missingTemplateId:D}/versions",
                "/api/documents",
                $"/api/documents/{missingDocumentId:D}/events",
                $"/api/promoter/batches/{Guid.NewGuid():D}/report"
            };

            foreach (var path in additionalProtectedGetPaths)
            {
                using var anonymousRequest = await client.GetAsync(path, Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousRequest.StatusCode);

                using var forgedRequest = await SendProtectedAsync(
                    client, HttpMethod.Get, path, forgedEndpointToken);
                Assert.Equal(HttpStatusCode.Unauthorized, forgedRequest.StatusCode);

                using var currentSessionRequest = await SendProtectedAsync(
                    client, HttpMethod.Get, path, first);
                Assert.NotEqual(HttpStatusCode.Unauthorized, currentSessionRequest.StatusCode);
            }

            // These notification POST routes operate only on the synthetic workspace
            // owned by this test. They do not create, post, or alter financial ledger entries.
            var syntheticNotificationPostPaths = new[]
            {
                "/api/notifications/refresh",
                $"/api/notifications/{Guid.NewGuid():D}/read",
                "/api/notifications/read-all"
            };

            foreach (var path in syntheticNotificationPostPaths)
            {
                using var anonymousRequest = await SendProtectedAsync(
                    client, HttpMethod.Post, path, null);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousRequest.StatusCode);

                using var forgedRequest = await SendProtectedAsync(
                    client, HttpMethod.Post, path, forgedEndpointToken);
                Assert.Equal(HttpStatusCode.Unauthorized, forgedRequest.StatusCode);

                using var currentSessionRequest = await SendProtectedAsync(
                    client, HttpMethod.Post, path, first);
                Assert.NotEqual(HttpStatusCode.Unauthorized, currentSessionRequest.StatusCode);
            }

            // Lifecycle handlers build their responses and audit while their
            // own runtime remains protected. Exercise real HTTP compatibility.
            const string newKey = "SYN-http-lock-rekeyed-passphrase-2026";
            using var rekey = await client.PostAsJsonAsync("/api/auth/rekey",
                new { currentPassphrase = Passphrase, newPassphrase = newKey }, Ct);
            Assert.Equal(HttpStatusCode.OK, rekey.StatusCode);
            using var afterRekeyAudit = await SendProtectedAsync(client, HttpMethod.Get, "/api/audit-log", first);
            Assert.Equal(HttpStatusCode.OK, afterRekeyAudit.StatusCode);
            using var afterRekeyJson = JsonDocument.Parse(await afterRekeyAudit.Content.ReadAsStringAsync(Ct));
            Assert.Contains(afterRekeyJson.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("action").GetString() == "auth.rekey");

            using var restore = await client.PostAsJsonAsync("/api/backup/restore",
                new { passphrase = Passphrase, fileBase64 = backupBase64 }, Ct);
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
            using var restoredJson = JsonDocument.Parse(await restore.Content.ReadAsStringAsync(Ct));
            Assert.True(restoredJson.RootElement.TryGetProperty("snapshot", out _));
            var restoredToken = restoredJson.RootElement.GetProperty("token").GetString()!;
            Assert.NotEqual(first, restoredToken);
            using var staleAfterRestore = await SendWorkspaceAsync(client, first);
            Assert.Equal(HttpStatusCode.Unauthorized, staleAfterRestore.StatusCode);
            using var staleLedgerAfterRestore = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=OPN", first);
            Assert.Equal(HttpStatusCode.Unauthorized, staleLedgerAfterRestore.StatusCode);
            first = restoredToken;
            using var restoreAudit = await SendProtectedAsync(client, HttpMethod.Get, "/api/audit-log", first);
            Assert.Equal(HttpStatusCode.OK, restoreAudit.StatusCode);
            using var restoreAuditJson = JsonDocument.Parse(await restoreAudit.Content.ReadAsStringAsync(Ct));
            Assert.Contains(restoreAuditJson.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("action").GetString() == "auth.restore");
            Assert.DoesNotContain(restoreAuditJson.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("action").GetString() == "auth.rekey");

            using var missing = await client.PostAsync("/api/auth/lock", null, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
            using var forged = await SendLockAsync(client, new string('a', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
            using var workspace = await SendWorkspaceAsync(client, first);
            Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);

            using var locked = await SendLockAsync(client, first);
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
            using var repeated = await SendLockAsync(client, first);
            Assert.Equal(HttpStatusCode.Unauthorized, repeated.StatusCode);
            using var unlock = await client.PostAsJsonAsync("/api/auth/unlock", new { passphrase = Passphrase }, Ct);
            Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
            using var unlocked = JsonDocument.Parse(await unlock.Content.ReadAsStringAsync(Ct));
            var second = unlocked.RootElement.GetProperty("token").GetString()!;
            Assert.NotEqual(first, second);
            using var stale = await SendLockAsync(client, first);
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
            using var staleLedger = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=SDC", first);
            Assert.Equal(HttpStatusCode.Unauthorized, staleLedger.StatusCode);
            using var currentLedger = await SendProtectedAsync(
                client, HttpMethod.Get, "/api/ledger/entries?accountCode=SDC", second);
            Assert.Equal(HttpStatusCode.OK, currentLedger.StatusCode);
            using var currentLedgerJson = JsonDocument.Parse(await currentLedger.Content.ReadAsStringAsync(Ct));
            Assert.Equal("SDC", currentLedgerJson.RootElement.GetProperty("accountCode").GetString());
            using var currentWorkspace = await SendWorkspaceAsync(client, second);
            Assert.Equal(HttpStatusCode.OK, currentWorkspace.StatusCode);
            using var currentLock = await SendLockAsync(client, second);
            Assert.Equal(HttpStatusCode.OK, currentLock.StatusCode);

        }
        finally
        {
            if (server is not null)
            {
                if (!server.HasExited) server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync(CancellationToken.None);
                if (stdout is not null) await stdout;
                if (stderr is not null) _ = await stderr;
                server.Dispose();
            }
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<HttpResponseMessage> SendProtectedAsync(
        HttpClient client, HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> SendLockAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/lock");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> SendWorkspaceAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/workspace");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Ct);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ComptaOPN.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Synthetic test could not find the repository root.");
    }
}
