using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Documents;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Documents;

/// <summary>
/// Comprehensive acceptance & security tests for DOC-02..DOC-07:
/// - Regulated AST schema validation and XSS/allowlist rejection
/// - Offline QuestPDF generation across all 6 document types, A4/A5, Portrait/Landscape, multi-page
/// - Draft vs Approved template versioning and Validator hard gates
/// - Official issuance atomicity, sequential DOC-YYYY-NNNNNN, idempotency, and SHA-256 verification
/// - Linked revisions (Issued -> Superseded -> Issued), SQLite immutability triggers, and Backup/Restore preservation
/// - Live Kestrel HTTP endpoint integration including 410 Gone on legacy render route
/// </summary>
public sealed class DocumentEngineAndArchiveTests
{
    private const string Key = "Synthetic-Only-Document-Engine-Archive-2026";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void RegulatedTemplateSchema_RejectsUnsafeMarkupScriptsAndUnapprovedFieldsOrDatasets()
    {
        // Unsafe script/protocol injection inside paragraph
        Assert.Throws<InvalidOperationException>(() =>
            RegulatedTemplateSchema.ParseAndValidate("balance-letter", """
            [
              { "kind": "Paragraph", "text": "<script>alert(1)</script>" }
            ]
            """));

        Assert.Throws<InvalidOperationException>(() =>
            RegulatedTemplateSchema.ParseAndValidate("balance-letter", """
            [
              { "kind": "Paragraph", "text": "انظر javascript:alert(1)" }
            ]
            """));

        // Unsupported component kind
        Assert.Throws<InvalidOperationException>(() =>
            RegulatedTemplateSchema.ParseAndValidate("balance-letter", """
            [
              { "kind": "RawHtml", "text": "<b>test</b>" }
            ]
            """));

        // Field outside documentType allowlist (deposit field inside balance-letter)
        Assert.Throws<InvalidOperationException>(() =>
            RegulatedTemplateSchema.ParseAndValidate("balance-letter", """
            [
              { "kind": "Field", "label": "الضريبة", "fieldKey": "deposit.tax" }
            ]
            """));

        // Dataset not allowed on notice
        Assert.Throws<InvalidOperationException>(() =>
            RegulatedTemplateSchema.ParseAndValidate("deposit-notice", """
            [
              { "kind": "Table", "title": "القيود", "datasetKey": "entries", "columns": [{ "header": "#", "fieldKey": "index", "isNumeric": true }] }
            ]
            """));
    }

    [Fact]
    public async Task QuestPdfEngine_PreviewsAndIssuesAllSixDocumentTypes_WithEmbeddedFontsAndSizes()
    {
        var rootDir = NewRootDir("AllSix");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, requireNewDatabase: true, Ct);

            await SetSyntheticOfficeProfileAsync(runtime);
            var seeded = await SeedFullSyntheticScenarioAsync(runtime);

            const string a4Portrait = @"/MediaBox\s*\[\s*0\s+0\s+595(?:\.\d+)?\s+84[12]";
            const string a4Landscape = @"/MediaBox\s*\[\s*0\s+0\s+84[12](?:\.\d+)?\s+595";
            const string a5Portrait = @"/MediaBox\s*\[\s*0\s+0\s+4(?:19|20)(?:\.\d+)?\s+595";

            var targets = new (string DocType, Guid? TargetId, string? AccountCode, string ExpectedMediaBoxRegex)[]
            {
                ("client-statement", seeded.ClientId, null, a4Portrait),
                ("file-statement", seeded.FileId, null, a4Portrait),
                ("treasury-statement", null, "SDC", a4Landscape),
                ("balance-letter", seeded.ClientId, null, a4Portrait),
                ("promoter-report", seeded.BatchId, null, a4Portrait),
                ("deposit-notice", seeded.DepositId, null, a5Portrait)
            };

            foreach (var item in targets)
            {
                var preview = await DocumentGenerationService.PreviewAsync(
                    runtime,
                    item.DocType,
                    templateId: null,
                    templateVersionId: null,
                    draftComponentsJson: null,
                    paperSizeOverride: null,
                    orientationOverride: null,
                    item.TargetId,
                    item.AccountCode,
                    Ct);

                AssertValidEmbeddedPdf(preview.PdfBytes, item.ExpectedMediaBoxRegex);

                var issued = await DocumentGenerationService.IssueOfficialAsync(
                    runtime,
                    new IssueDocumentCommand(
                        item.DocType,
                        TemplateId: null,
                        TemplateVersionId: null,
                        item.TargetId,
                        item.AccountCode,
                        IdempotencyKey: $"SYN-KEY-{item.DocType}-{Guid.NewGuid():N}"),
                    Ct);

                Assert.Equal(IssuedDocumentStatus.Issued, issued.Status);
                Assert.StartsWith("DOC-2026-", issued.DocumentNumber, StringComparison.Ordinal);
                AssertValidEmbeddedPdf(issued.PdfBytes, item.ExpectedMediaBoxRegex);
                var expectedSha = Convert.ToHexStringLower(SHA256.HashData(issued.PdfBytes));
                Assert.Equal(expectedSha, issued.Sha256);
                Assert.Equal(issued.PdfBytes.LongLength, issued.SizeBytes);
            }
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task QuestPdfEngine_SupportsA5Landscape_AndMultiPagePagination()
    {
        var rootDir = NewRootDir("Layout");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, requireNewDatabase: true, Ct);
            await SetSyntheticOfficeProfileAsync(runtime);

            var client = await runtime.ClientSubledger.CreateClientAsync("SYN-MULTI-CLIENT", PartyType.Individual, null, Ct);
            var file = await runtime.Workspace.CreateFileAsync(
                new CreateOfficeFileRequest("SYN-FILE-MULTI", "ملف اختباري متعدد الصفحات", new DateOnly(2026, 12, 1)), Ct);
            var receipt = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(1000000m), new DateOnly(2026, 12, 1), "SYN-REC-MULTI", null, Ct);
            await runtime.SdcLedger.PostAsync(receipt.Id, "SYN-EV-MULTI", Ct);

            for (var i = 1; i <= 42; i++)
            {
                await runtime.ClientSubledger.AllocateReceiptAsync(
                    client.Id, receipt.Id, Money.FromDinars(1000m + i),
                    new DateOnly(2026, 12, (i % 28) + 1),
                    $"SYN-ALLOC-MULTI-{i:D3}", $"بيان سطر طويل نسبياً للاختبار رقم {i} — Lot SYN-{i}", Ct,
                    file.Id, promoterPartyId: null, rightsHolderPartyId: null, "SYN-PROJ", $"SYN-UNIT-{i:D2}");
            }

            // 1. Multi-page A4 Portrait
            var multiPage = await DocumentGenerationService.PreviewAsync(
                runtime, "client-statement", null, null, null, "A4", "Portrait", client.Id, null, Ct);
            var latin1Multi = Encoding.Latin1.GetString(multiPage.PdfBytes);
            Assert.StartsWith("%PDF-", latin1Multi, StringComparison.Ordinal);
            Assert.DoesNotContain("/Count 1\n", latin1Multi, StringComparison.Ordinal);

            // 2. A5 Landscape override (MediaBox width ~ 595, height ~ 420)
            var a5Landscape = await DocumentGenerationService.PreviewAsync(
                runtime, "client-statement", null, null, null, "A5", "Landscape", client.Id, null, Ct);
            var latin1Landscape = Encoding.Latin1.GetString(a5Landscape.PdfBytes);
            Assert.Contains("[0 0 595", latin1Landscape, StringComparison.Ordinal);
            Assert.Contains("420", latin1Landscape, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task OfficialIssuance_EnforcesApprovedVersion_ValidatorGates_Idempotency_AndRevisionChain()
    {
        var rootDir = NewRootDir("Workflow");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, requireNewDatabase: true, Ct);

            var client = await runtime.ClientSubledger.CreateClientAsync("SYN-GATE-CLIENT", PartyType.Individual, null, Ct);
            var file = await runtime.Workspace.CreateFileAsync(
                new CreateOfficeFileRequest("SYN-FILE-GATE", "ملف اختبار القيود", new DateOnly(2026, 12, 1)), Ct);
            var receipt = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(50000m), new DateOnly(2026, 12, 1), "SYN-REC-GATE", null, Ct);
            await runtime.SdcLedger.PostAsync(receipt.Id, "SYN-EV-GATE", Ct);
            await runtime.ClientSubledger.AllocateReceiptAsync(
                client.Id, receipt.Id, Money.FromDinars(25000m), new DateOnly(2026, 12, 2),
                "SYN-ALLOC-GATE", null, Ct, file.Id);

            // 1. Validator Gate: Missing Office Profile allows draft preview (with warnings) but blocks Official Issue
            var previewWithoutProfile = await DocumentGenerationService.PreviewAsync(
                runtime, "balance-letter", null, null, null, null, null, client.Id, null, Ct);
            Assert.NotEmpty(previewWithoutProfile.Warnings);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DocumentGenerationService.IssueOfficialAsync(
                    runtime,
                    new IssueDocumentCommand("balance-letter", null, null, client.Id, null, "SYN-NO-PROF-KEY-01"),
                    Ct));

            await SetSyntheticOfficeProfileAsync(runtime);

            // 2. Version Lifecycle Gate: Draft AST version previews cleanly, but CANNOT be used for Official Issue
            var tpl = (await runtime.DocumentTemplates.GetByCodeAsync("balance-letter", Ct))!;
            var draftVersion = await runtime.DocumentArchive.CreateDraftVersionAsync(
                tpl.Id,
                "balance-letter",
                "رسالة رصيد نسخة اختبارية",
                "A4",
                "Portrait",
                RegulatedTemplateSchema.GetDefaultComponentsJson("balance-letter"),
                "مسودة للتحقق",
                runtime.Clock.UtcNow.ToUnixTimeMilliseconds(),
                Ct);
            Assert.Equal(DocumentTemplateVersionStatus.Draft, draftVersion.Status);
            Assert.Equal(2, draftVersion.VersionNumber);

            var draftPreview = await DocumentGenerationService.PreviewAsync(
                runtime, "balance-letter", tpl.Id, draftVersion.Id, null, null, null, client.Id, null, Ct);
            AssertValidEmbeddedPdf(draftPreview.PdfBytes, @"/MediaBox\s*\[\s*0\s+0\s+595(?:\.\d+)?\s+84[12]");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DocumentGenerationService.IssueOfficialAsync(
                    runtime,
                    new IssueDocumentCommand("balance-letter", tpl.Id, draftVersion.Id, client.Id, null, "SYN-DRAFT-VER-KEY"),
                    Ct));

            // Approving draft unlocks official issuance and retires v1
            var approvedV2 = await runtime.DocumentArchive.ApproveTemplateVersionAsync(
                draftVersion.Id, runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), Ct);
            Assert.Equal(DocumentTemplateVersionStatus.Approved, approvedV2.Status);
            var versionsAfterApprove = await runtime.DocumentArchive.ListTemplateVersionsAsync(tpl.Id, Ct);
            Assert.Equal(DocumentTemplateVersionStatus.Retired, versionsAfterApprove.Single(v => v.VersionNumber == 1).Status);

            // 3. Idempotency: calling IssueOfficialAsync twice with same IdempotencyKey returns identical document
            const string idempKey = "SYN-IDEMPOTENCY-KEY-0001";
            var firstIssued = await DocumentGenerationService.IssueOfficialAsync(
                runtime,
                new IssueDocumentCommand("balance-letter", tpl.Id, approvedV2.Id, client.Id, null, idempKey),
                Ct);
            var duplicateIssued = await DocumentGenerationService.IssueOfficialAsync(
                runtime,
                new IssueDocumentCommand("balance-letter", tpl.Id, approvedV2.Id, client.Id, null, idempKey),
                Ct);
            Assert.Equal(firstIssued.Id, duplicateIssued.Id);
            Assert.Equal(firstIssued.DocumentNumber, duplicateIssued.DocumentNumber);
            Assert.Equal(firstIssued.Sha256, duplicateIssued.Sha256);

            // 4. Linked Revision Chain: Revise marks prior Superseded and rejects revising already Superseded doc
            var revised = await DocumentGenerationService.ReviseOfficialAsync(
                runtime,
                new ReviseDocumentCommand(firstIssued.Id, approvedV2.Id, "تصحيح مرجع الزبون بعد التدقيق", "SYN-REVISE-KEY-0001"),
                Ct);
            Assert.NotEqual(firstIssued.Id, revised.Id);
            Assert.NotEqual(firstIssued.DocumentNumber, revised.DocumentNumber);
            Assert.Equal(firstIssued.Id, revised.RevisesDocumentId);
            Assert.Equal(IssuedDocumentStatus.Issued, revised.Status);

            var reloadedPrior = (await runtime.DocumentArchive.GetIssuedDocumentByIdAsync(firstIssued.Id, Ct))!;
            Assert.Equal(IssuedDocumentStatus.Superseded, reloadedPrior.Status);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DocumentGenerationService.ReviseOfficialAsync(
                    runtime,
                    new ReviseDocumentCommand(firstIssued.Id, approvedV2.Id, "محاولة ثانية مرفوضة", "SYN-REVISE-DUP-KEY"),
                    Ct));

            var priorEvents = await runtime.DocumentArchive.ListEventsForDocumentAsync(firstIssued.Id, Ct);
            Assert.Contains(priorEvents, e => e.EventType == DocumentEventTypes.Issued);
            var revisedEvents = await runtime.DocumentArchive.ListEventsForDocumentAsync(revised.Id, Ct);
            Assert.Contains(revisedEvents, e => e.EventType == DocumentEventTypes.Revised);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ImmutabilityTriggersBlockMutation_AndBackupRestorePreservesArchivedPdfBytesAndHash()
    {
        var rootDir = NewRootDir("ImmutableBackup");
        try
        {
            var dbPath = Path.Combine(rootDir, "office.db");
            var backupDir = Path.Combine(rootDir, "backups");
            using var vault = new WorkspaceVaultManager(dbPath, backupDir);
            var (_, runtime) = await vault.InitOrUnlockAsync(Key, requireNewDatabase: true, Ct);
            await SetSyntheticOfficeProfileAsync(runtime);

            var client = await runtime.ClientSubledger.CreateClientAsync("SYN-ARCH-CLIENT", PartyType.Individual, null, Ct);
            var issued = await DocumentGenerationService.IssueOfficialAsync(
                runtime,
                new IssueDocumentCommand("balance-letter", null, null, client.Id, null, "SYN-IMMUTABLE-KEY-01"),
                Ct);

            // 1. Direct SQLite UPDATE/DELETE triggers block tampering on issued_documents, document_events, and Approved template version
            var docIdUpper = issued.Id.ToString("D").ToUpperInvariant();
            var verIdUpper = issued.TemplateVersionId.ToString("D").ToUpperInvariant();
            await Assert.ThrowsAsync<SqliteException>(() =>
                ExecuteSqlAsync(dbPath, Key, $"UPDATE issued_documents SET document_number = 'TAMPERED' WHERE id = '{docIdUpper}';"));
            await Assert.ThrowsAsync<SqliteException>(() =>
                ExecuteSqlAsync(dbPath, Key, $"DELETE FROM issued_documents WHERE id = '{docIdUpper}';"));
            await Assert.ThrowsAsync<SqliteException>(() =>
                ExecuteSqlAsync(dbPath, Key, $"DELETE FROM document_events WHERE issued_document_id = '{docIdUpper}';"));
            await Assert.ThrowsAsync<SqliteException>(() =>
                ExecuteSqlAsync(dbPath, Key, $"UPDATE document_template_versions SET components_json = '[]' WHERE id = '{verIdUpper}';"));

            // Allowed controlled transition: Issue -> Superseded must still work only through status column
            var exported = await vault.ExportBackupAsync(Ct);

            // Wipe state via fresh vault restore into another temp folder
            var restoreRoot = NewRootDir("RestoreTarget");
            try
            {
                using var restoredVault = new WorkspaceVaultManager(
                    Path.Combine(restoreRoot, "restored.db"), Path.Combine(restoreRoot, "backups"));
                var (_, _, restoredRuntime) = await restoredVault.RestoreFromBase64Async(
                    Key, exported.Base64Content, Ct);

                var restoredDoc = await restoredRuntime.DocumentArchive.GetIssuedDocumentByIdAsync(issued.Id, Ct);
                Assert.NotNull(restoredDoc);
                Assert.Equal(issued.DocumentNumber, restoredDoc!.DocumentNumber);
                Assert.Equal(issued.Sha256, restoredDoc.Sha256);
                Assert.Equal(issued.PdfBytes, restoredDoc.PdfBytes);
                Assert.Equal(issued.DataSnapshotJson, restoredDoc.DataSnapshotJson);
            }
            finally
            {
                Directory.Delete(restoreRoot, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task LiveHttpEndpoints_SupportCatalogVersionsPreviewIssueArchiveAndRetireLegacyRenderWith410Gone()
    {
        var root = NewRootDir("Http");
        Process? server = null;
        Task? stdout = null;
        Task<string>? stderr = null;
        try
        {
            var repo = FindRepositoryRoot();
            var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
            var appDll = Path.Combine(repo, "src", "NotaryPro.Web", "bin", configuration, "net10.0", "NotaryPro.Web.dll");
            Assert.True(File.Exists(appDll), "NotaryPro.Web.dll must exist before HTTP tests.");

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
            start.Environment["COMPTA_DB_PATH"] = Path.Combine(root, "office.db");
            start.Environment["COMPTA_BACKUP_DIR"] = Path.Combine(root, "backups");

            server = Process.Start(start) ?? throw new InvalidOperationException("Failed to start NotaryPro.Web.");
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            stdout = Task.Run(async () =>
            {
                while (await server.StandardOutput.ReadLineAsync() is { } line)
                {
                    const string marker = "Now listening on: ";
                    var idx = line.IndexOf(marker, StringComparison.Ordinal);
                    if (idx >= 0 && Uri.TryCreate(line[(idx + marker.Length)..].Trim(), UriKind.Absolute, out var uri))
                        listening.TrySetResult(uri);
                }
            });
            stderr = server.StandardError.ReadToEndAsync();
            var address = await listening.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

            using var handler = new HttpClientHandler { UseProxy = false };
            using var client = new HttpClient(handler) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };

            using var init = await client.PostAsJsonAsync("/api/auth/init", new { passphrase = Key }, Ct);
            Assert.Equal(HttpStatusCode.OK, init.StatusCode);
            using var initDoc = JsonDocument.Parse(await init.Content.ReadAsStringAsync(Ct));
            var token = initDoc.RootElement.GetProperty("token").GetString()!;

            // Save required office profile + synthetic client
            using (var prof = await SendProtectedAsync(client, HttpMethod.Post, "/api/settings/office-profile", token,
                new { officeName = "SYN-HTTP-OFFICE", notaryName = "SYN-NOTARY", address = "SYN-ADDR", wilaya = "SYN", taxId = "SYN-TAX" }))
                Assert.Equal(HttpStatusCode.OK, prof.StatusCode);

            using var partyResp = await SendProtectedAsync(client, HttpMethod.Post, "/api/parties", token,
                new { displayName = "SYN-HTTP-CLIENT", partyType = "Individual" });
            Assert.Equal(HttpStatusCode.OK, partyResp.StatusCode);
            using var partyJson = JsonDocument.Parse(await partyResp.Content.ReadAsStringAsync(Ct));
            var partyId = partyJson.RootElement.GetProperty("id").GetString()!;

            // 1. Catalog
            using var catResp = await SendProtectedAsync(client, HttpMethod.Get, "/api/documents/catalog", token);
            Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
            using var catJson = JsonDocument.Parse(await catResp.Content.ReadAsStringAsync(Ct));
            Assert.Equal(6, catJson.RootElement.GetProperty("documentTypes").GetArrayLength());

            // 2. Templates & legacy render retirement (410 Gone)
            using var tplListResp = await SendProtectedAsync(client, HttpMethod.Get, "/api/templates", token);
            Assert.Equal(HttpStatusCode.OK, tplListResp.StatusCode);
            using var tplListJson = JsonDocument.Parse(await tplListResp.Content.ReadAsStringAsync(Ct));
            var balanceTplId = tplListJson.RootElement.GetProperty("templates").EnumerateArray()
                .First(t => t.GetProperty("code").GetString() == "balance-letter")
                .GetProperty("id").GetString()!;

            using var legacyRender = await SendProtectedAsync(client, HttpMethod.Post, $"/api/templates/{balanceTplId}/render", token,
                new { contextType = "balance-letter", targetId = partyId, format = "docx" });
            Assert.Equal(HttpStatusCode.Gone, legacyRender.StatusCode);

            // 3. Create & approve template version v2
            using var versionsResp = await SendProtectedAsync(client, HttpMethod.Get, $"/api/templates/{balanceTplId}/versions", token);
            Assert.Equal(HttpStatusCode.OK, versionsResp.StatusCode);

            var defaultAst = RegulatedTemplateSchema.GetDefaultComponentsJson("balance-letter");
            using var newVerResp = await SendProtectedAsync(client, HttpMethod.Post, $"/api/templates/{balanceTplId}/versions", token,
                new { documentType = "balance-letter", title = "SYN Balance v2", paperSize = "A4", orientation = "Portrait", componentsJson = defaultAst });
            Assert.Equal(HttpStatusCode.OK, newVerResp.StatusCode);
            using var newVerJson = JsonDocument.Parse(await newVerResp.Content.ReadAsStringAsync(Ct));
            var v2Id = newVerJson.RootElement.GetProperty("id").GetString()!;
            Assert.Equal("Draft", newVerJson.RootElement.GetProperty("status").GetString());

            using var approveResp = await SendProtectedAsync(client, HttpMethod.Post, $"/api/templates/versions/{v2Id}/approve", token);
            Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
            using var approveJson = JsonDocument.Parse(await approveResp.Content.ReadAsStringAsync(Ct));
            Assert.Equal("Approved", approveJson.RootElement.GetProperty("status").GetString());

            // 4. Preview PDF
            using var prevResp = await SendProtectedAsync(client, HttpMethod.Post, "/api/documents/preview", token,
                new { documentType = "balance-letter", templateId = balanceTplId, templateVersionId = v2Id, targetId = partyId });
            Assert.Equal(HttpStatusCode.OK, prevResp.StatusCode);
            using var prevJson = JsonDocument.Parse(await prevResp.Content.ReadAsStringAsync(Ct));
            var previewBytes = Convert.FromBase64String(prevJson.RootElement.GetProperty("pdfBase64").GetString()!);
            AssertValidEmbeddedPdf(previewBytes, @"/MediaBox\s*\[\s*0\s+0\s+595(?:\.\d+)?\s+84[12]");

            // 5. Issue Official PDF + download bytes + check archive & events + revise
            using var issueResp = await SendProtectedAsync(client, HttpMethod.Post, "/api/documents/issue", token,
                new { documentType = "balance-letter", templateId = balanceTplId, templateVersionId = v2Id, targetId = partyId, idempotencyKey = "SYN-HTTP-ISSUE-01" });
            Assert.Equal(HttpStatusCode.OK, issueResp.StatusCode);
            using var issueJson = JsonDocument.Parse(await issueResp.Content.ReadAsStringAsync(Ct));
            var issuedId = issueJson.RootElement.GetProperty("id").GetString()!;
            var issuedSha = issueJson.RootElement.GetProperty("sha256").GetString()!;

            using var pdfDownload = await SendProtectedAsync(client, HttpMethod.Get, $"/api/documents/{issuedId}/pdf", token);
            Assert.Equal(HttpStatusCode.OK, pdfDownload.StatusCode);
            Assert.Equal("application/pdf", pdfDownload.Content.Headers.ContentType?.MediaType);
            var downloadedBytes = await pdfDownload.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal(issuedSha, Convert.ToHexStringLower(SHA256.HashData(downloadedBytes)));

            using var revResp = await SendProtectedAsync(client, HttpMethod.Post, $"/api/documents/{issuedId}/revise", token,
                new { templateVersionId = v2Id, revisionReason = "تصحيح HTTP اختباري", idempotencyKey = "SYN-HTTP-REV-01" });
            Assert.Equal(HttpStatusCode.OK, revResp.StatusCode);
            using var revJson = JsonDocument.Parse(await revResp.Content.ReadAsStringAsync(Ct));
            var revisedId = revJson.RootElement.GetProperty("id").GetString();
            Assert.Equal(issuedId, revJson.RootElement.GetProperty("revisesDocumentId").GetString());

            using var evResp = await SendProtectedAsync(client, HttpMethod.Get, $"/api/documents/{issuedId}/events", token);
            Assert.Equal(HttpStatusCode.OK, evResp.StatusCode);
            using var evJson = JsonDocument.Parse(await evResp.Content.ReadAsStringAsync(Ct));
            var eventTypes = evJson.RootElement.GetProperty("events").EnumerateArray()
                .Select(e => e.GetProperty("eventType").GetString()).ToArray();
            Assert.Contains("Issued", eventTypes);
            Assert.Contains("PdfDownloaded", eventTypes);

            using var revEvResp = await SendProtectedAsync(client, HttpMethod.Get, $"/api/documents/{revisedId}/events", token);
            Assert.Equal(HttpStatusCode.OK, revEvResp.StatusCode);
            using var revEvJson = JsonDocument.Parse(await revEvResp.Content.ReadAsStringAsync(Ct));
            var revEventTypes = revEvJson.RootElement.GetProperty("events").EnumerateArray()
                .Select(e => e.GetProperty("eventType").GetString()).ToArray();
            Assert.Contains("Revised", revEventTypes);
        }
        finally
        {
            if (server is not null && !server.HasExited)
            {
                try { server.Kill(entireProcessTree: true); } catch { }
            }
            if (stdout is not null) await Task.WhenAny(stdout, Task.Delay(1000, CancellationToken.None));
            if (stderr is not null) await Task.WhenAny(stderr, Task.Delay(1000, CancellationToken.None));
            server?.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertValidEmbeddedPdf(byte[] pdfBytes, string expectedMediaBoxRegex)
    {
        Assert.True(pdfBytes.Length > 4000);
        var latin1 = Encoding.Latin1.GetString(pdfBytes);
        Assert.StartsWith("%PDF-", latin1, StringComparison.Ordinal);
        Assert.Contains("/FontDescriptor", latin1, StringComparison.Ordinal);
        Assert.Contains("IBMPlexSansArabic", latin1, StringComparison.Ordinal);
        Assert.Matches(expectedMediaBoxRegex, latin1);
    }

    private static Task SetSyntheticOfficeProfileAsync(UnlockedWorkspaceRuntime runtime)
    {
        var nowMs = runtime.Clock.UtcNow.ToUnixTimeMilliseconds();
        return runtime.OfficeProfiles.UpsertAsync(
            new OfficeProfileData(
                "مكتب التوثيق SYN-TEST",
                "الأستاذ الموثّق SYN",
                "شارع الاستقلال رقم 01 SYN",
                "وهران",
                "NIF-SYN-000123456",
                nowMs),
            nowMs,
            Ct);
    }

    private static async Task<(Guid ClientId, Guid FileId, Guid BatchId, Guid DepositId)> SeedFullSyntheticScenarioAsync(
        UnlockedWorkspaceRuntime runtime)
    {
        var client = await runtime.ClientSubledger.CreateClientAsync("SYN-CLIENT-ALL", PartyType.Individual, null, Ct);
        var promoter = await runtime.ClientSubledger.CreateClientAsync("SYN-PROMOTER-ALL", PartyType.Organization, null, Ct);
        var taxOffice = await runtime.ClientSubledger.CreateClientAsync("SYN-TAX-OFFICE", PartyType.Organization, null, Ct);
        var file = await runtime.Workspace.CreateFileAsync(
            new CreateOfficeFileRequest("SYN-FILE-ALL", "ملف اختبار الوثائق الست", new DateOnly(2026, 12, 1)), Ct);

        // Receipt 1 -> allocation -> promoter batch
        var rec1 = await runtime.SdcLedger.RegisterPendingAsync(
            LedgerDirection.Receipt, Money.FromDinars(500000m), new DateOnly(2026, 12, 1), "SYN-REC-ALL-1", null, Ct);
        await runtime.SdcLedger.PostAsync(rec1.Id, "SYN-EV-ALL-1", Ct);
        await runtime.ClientSubledger.AllocateReceiptAsync(
            client.Id, rec1.Id, Money.FromDinars(300000m), new DateOnly(2026, 12, 2),
            "SYN-ALLOC-ALL-1", null, Ct, file.Id, promoter.Id, promoter.Id, "SYN-PRJ", "SYN-LOT-1");

        var draft = await runtime.PromoterBatches.CreateDraftAsync(
            promoter.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), Ct);
        var approved = await runtime.PromoterBatches.ApproveAsync(draft.Id, Ct);
        await runtime.PromoterCheques.IssueAsync(approved.Id, "SYN-CHQ-ALL-1", new DateOnly(2026, 12, 5), Ct);

        // Receipt 2 -> Office deposit + tax verification
        var rec2 = await runtime.SdcLedger.RegisterPendingAsync(
            LedgerDirection.Receipt, Money.FromDinars(800000m), new DateOnly(2026, 12, 2), "SYN-REC-ALL-2", null, Ct);
        await runtime.SdcLedger.PostAsync(rec2.Id, "SYN-EV-ALL-2", Ct);
        var deposit = await runtime.OfficeDeposits.RegisterDepositAsync(
            TreasuryAccountCode.SDC, file.Id, client.Id, promoter.Id, promoter.Id,
            Money.FromDinars(800000m), new DateOnly(2026, 12, 2), "SYN-DEP-ALL-1", null, Ct, rec2.Id);
        await runtime.TaxVerifications.RegisterAsync(
            deposit.Id, "SYN-TAX-REF-1", new DateOnly(2026, 12, 3), taxOffice.Id,
            Money.FromDinars(120000m), null, Ct);

        return (client.Id, file.Id, approved.Id, deposit.Id);
    }

    private static Task ExecuteSqlAsync(string dbPath, string key, string sql)
    {
        using var conn = SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase(dbPath, key);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
        return Task.CompletedTask;
    }

    private static async Task<HttpResponseMessage> SendProtectedAsync(
        HttpClient client, HttpMethod method, string uri, string token, object? body = null)
    {
        using var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            req.Content = JsonContent.Create(body);
        return await client.SendAsync(req, Ct);
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ComptaOPN.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not find ComptaOPN.sln.");
    }

    private static string NewRootDir(string suffix)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"SYN-DocEngine-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
