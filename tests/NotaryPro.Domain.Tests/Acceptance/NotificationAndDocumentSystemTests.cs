using System.IO.Compression;
using System.Text;
using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Services;

namespace NotaryPro.Domain.Tests.Acceptance;

/// <summary>
/// Acceptance coverage for the operational notification system and the
/// professional document studio (schema v19). Synthetic data only.
/// </summary>
public sealed class NotificationAndDocumentSystemTests
{
    private const string Key = "Synthetic-Only-Notifications-Documents-2026";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FreshDatabase_SeedsSixDocumentTemplates()
    {
        var rootDir = NewRootDir("SeedTemplates");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(
                Key, requireNewDatabase: true, CancellationToken);

            var templates = await runtime.DocumentTemplates.ListAsync(CancellationToken);
            Assert.Equal(6, templates.Count);
            Assert.Contains(templates, t => t.Code == "client-statement" && t.IsActive);
            Assert.Contains(templates, t => t.Code == "file-statement" && t.IsActive);
            Assert.Contains(templates, t => t.Code == "treasury-statement" && t.IsActive);
            Assert.Contains(templates, t => t.Code == "balance-letter" && t.IsActive);
            Assert.Contains(templates, t => t.Code == "promoter-report" && t.IsActive);
            Assert.Contains(templates, t => t.Code == "deposit-notice" && t.IsActive);
            Assert.All(templates, t => Assert.True(t.BodyHtml.Contains("{{", StringComparison.Ordinal)));
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task TemplateRepository_CrudAndCodeLookupRoundTrip()
    {
        var rootDir = NewRootDir("TemplateCrud");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(
                Key, requireNewDatabase: true, CancellationToken);

            var template = new DocumentTemplateData(
                Guid.NewGuid(), "SIM-TEST-DOC", "وثيقة اختبارية", "Notice",
                "A4", "Portrait", "<p>{{office.name}}</p>", true, 1, 1000L, 1000L);
            await runtime.DocumentTemplates.UpsertAsync(template, CancellationToken);

            var loaded = await runtime.DocumentTemplates.GetByCodeAsync("sim-test-doc", CancellationToken);
            Assert.NotNull(loaded);
            Assert.Equal(template.Id, loaded!.Id);
            Assert.Equal("SIM-TEST-DOC", loaded.Code);

            var updated = template with { Name = "وثيقة محدّثة", Version = 2, UpdatedAtUtcUnixMs = 2000L };
            await runtime.DocumentTemplates.UpsertAsync(updated, CancellationToken);
            var reloaded = await runtime.DocumentTemplates.GetByIdAsync(template.Id, CancellationToken);
            Assert.NotNull(reloaded);
            Assert.Equal(2, reloaded!.Version);
            Assert.Equal("وثيقة محدّثة", reloaded.Name);

            Assert.True(await runtime.DocumentTemplates.DeleteAsync(template.Id, CancellationToken));
            Assert.False(await runtime.DocumentTemplates.DeleteAsync(template.Id, CancellationToken));
            Assert.Null(await runtime.DocumentTemplates.GetByIdAsync(template.Id, CancellationToken));
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public void Renderer_SubstitutesScalarsEscapesHtml_AndExpandsLoops()
    {
        const string body = """
<p>مرحبا {{party.name}} — الرصيد {{totals.balance}}</p>
<p>غائب: {{missing.value}}</p>
{{#each entries}}<tr><td>{{index}}</td><td>{{label}}</td></tr>{{/each}}
""";
        var context = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["party"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = "أحمد <script>"
            },
            ["totals"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["balance"] = "1 234,56"
            },
            ["entries"] = new List<object?>
            {
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["label"] = "الأول" },
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["label"] = "الثاني" }
            }
        };

        var html = DocumentTemplateRenderer.Render(body, context);

        Assert.Contains("أحمد &lt;script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("1 234,56", html, StringComparison.Ordinal);
        Assert.Contains("<td>1</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>الأول</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>2</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>الثاني</td>", html, StringComparison.Ordinal);
        Assert.Contains("غائب: —", html, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Renderer_WrapFullPage_EmbedsOfficeHeaderAndBody()
    {
        var office = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["office"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = "مكتب الاختبار",
                ["notary"] = "الأستاذ اختبار",
                ["wilaya"] = "16",
                ["taxId"] = "160000000000000",
                ["address"] = "شارع الاختبار"
            },
            ["generatedOn"] = "05/12/2026"
        };

        var page = DocumentTemplateRenderer.WrapFullPage(
            "<h1 class=\"doc-title\">كشف</h1>", office, "كشف حساب", "A4", "Portrait");

        Assert.Contains("<html lang=\"ar\" dir=\"rtl\">", page, StringComparison.Ordinal);
        Assert.Contains("مكتب الاختبار", page, StringComparison.Ordinal);
        Assert.Contains("الأستاذ اختبار", page, StringComparison.Ordinal);
        Assert.Contains("<h1 class=\"doc-title\">كشف</h1>", page, StringComparison.Ordinal);
        Assert.Contains("@page { size: A4 Portrait;", page, StringComparison.Ordinal);
        Assert.DoesNotContain("__BODY__", page, StringComparison.Ordinal);
        Assert.DoesNotContain("__OFFICE_NAME__", page, StringComparison.Ordinal);
    }

    [Fact]
    public void DocxWriter_ProducesValidZipPackageWithWordDocument()
    {
        const string html = """
<h1>تقرير الاختبار</h1>
<p>نص عربي <strong>مهم</strong>.</p>
<table><tr><th>البند</th><th>المبلغ</th></tr><tr><td>رسوم</td><td>1 000,00</td></tr></table>
<ul><li>البند الأول</li><li>البند الثاني</li></ul>
""";
        var bytes = MinimalDocxWriter.Build(html, "A4", "Portrait");

        Assert.True(bytes.Length > 100);
        Assert.Equal((byte)'P', bytes[0]);
        Assert.Equal((byte)'K', bytes[1]);

        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("_rels/.rels"));
        var documentEntry = archive.GetEntry("word/document.xml");
        Assert.NotNull(documentEntry);

        using var reader = new StreamReader(documentEntry!.Open(), Encoding.UTF8);
        var documentXml = reader.ReadToEnd();
        Assert.Contains("<w:document", documentXml, StringComparison.Ordinal);
        Assert.Contains("تقرير الاختبار", documentXml, StringComparison.Ordinal);
        Assert.Contains("<w:tbl>", documentXml, StringComparison.Ordinal);
        Assert.Contains("البند الأول", documentXml, StringComparison.Ordinal);
        Assert.Contains("1 000,00", documentXml, StringComparison.Ordinal);
        Assert.Contains("<w:bidi/>", documentXml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotificationEngine_FreshWorkspaceIsQuiet_AndNegativeBalanceRaisesCritical()
    {
        var rootDir = NewRootDir("EngineRules");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(
                Key, requireNewDatabase: true, CancellationToken);

            // A brand-new workspace (zero balances, no activity) stays silent.
            var quiet = await NotificationEngine.ComputeActiveAsync(runtime, CancellationToken);
            Assert.Empty(quiet);

            // Push SDC into overdraft: 100 دج in, 500 دج out → −400 دج.
            var receipt = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Receipt, Money.FromDinars(100m), new DateOnly(2026, 12, 1),
                "SIM-NOTIF-REC", null, CancellationToken);
            await runtime.SdcLedger.PostAsync(receipt.Id, "SIM-NOTIF-EV-REC", CancellationToken);
            var payment = await runtime.SdcLedger.RegisterPendingAsync(
                LedgerDirection.Disbursement, Money.FromDinars(500m), new DateOnly(2026, 12, 2),
                "SIM-NOTIF-PAY", null, CancellationToken);
            await runtime.SdcLedger.PostAsync(payment.Id, "SIM-NOTIF-EV-PAY", CancellationToken);

            var active = await NotificationEngine.ComputeActiveAsync(runtime, CancellationToken);
            var critical = Assert.Single(active, n => n.Kind == "treasury.negative.SDC");
            Assert.Equal("Critical", critical.Severity);
            Assert.Contains("400", critical.Body, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task NotificationRepository_ReconcileDeduplicates_PreservesReadState_AndPrunesResolved()
    {
        var rootDir = NewRootDir("Reconcile");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(
                Key, requireNewDatabase: true, CancellationToken);

            var now = 1_800_000_000_000L;
            var first = new NotificationData(
                Guid.NewGuid(), "demo.rule", "Warning", "عنوان أولي", "نص أولي",
                "Demo", "E1", "demo.rule:E1", now, null, null);

            await runtime.Notifications.ReconcileAsync(new[] { first }, now, cancellationToken: CancellationToken);
            var list = await runtime.Notifications.ListAsync(100, unreadOnly: false, CancellationToken);
            Assert.Single(list);
            Assert.Equal("عنوان أولي", list[0].Title);
            Assert.Null(list[0].ReadAtUtcUnixMs);

            // Same dedupe key with a fresh id/title: upsert must not duplicate.
            var refreshed = first with { Id = Guid.NewGuid(), Title = "عنوان محدّث", Body = "نص محدّث" };
            await runtime.Notifications.ReconcileAsync(new[] { refreshed }, now + 1000, cancellationToken: CancellationToken);
            list = await runtime.Notifications.ListAsync(100, unreadOnly: false, CancellationToken);
            var single = Assert.Single(list);
            Assert.Equal("عنوان محدّث", single.Title);
            Assert.Equal(now, single.CreatedAtUtcUnixMs); // creation time is immutable

            // Mark read, then reconcile the same active set: read state survives.
            Assert.True(await runtime.Notifications.MarkReadAsync(single.Id, now + 2000, CancellationToken));
            await runtime.Notifications.ReconcileAsync(new[] { refreshed }, now + 3000, cancellationToken: CancellationToken);
            list = await runtime.Notifications.ListAsync(100, unreadOnly: false, CancellationToken);
            Assert.Equal(now + 2000, Assert.Single(list).ReadAtUtcUnixMs);
            Assert.Equal(0, await runtime.Notifications.CountUnreadAsync(CancellationToken));

            // Rule resolves → empty active set prunes unread, keeps read history.
            await runtime.Notifications.ReconcileAsync(
                Array.Empty<NotificationData>(), now + 4000, cancellationToken: CancellationToken);
            list = await runtime.Notifications.ListAsync(100, unreadOnly: false, CancellationToken);
            Assert.Single(list);
            Assert.Equal("demo.rule:E1", list[0].DedupeKey);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task NotificationEngine_FullRefreshCycle_IsStableAcrossRuns()
    {
        var rootDir = NewRootDir("RefreshCycle");
        try
        {
            using var vault = new WorkspaceVaultManager(
                Path.Combine(rootDir, "office.db"), Path.Combine(rootDir, "backups"));
            var (_, runtime) = await vault.InitOrUnlockAsync(
                Key, requireNewDatabase: true, CancellationToken);

            var active = await NotificationEngine.ComputeActiveAsync(runtime, CancellationToken);
            Assert.Empty(active); // fresh workspace: zero balances and no activity

            var now = runtime.Clock.UtcNow.ToUnixTimeMilliseconds();
            for (var run = 0; run < 3; run++)
            {
                await runtime.Notifications.ReconcileAsync(
                    active, now + run, cancellationToken: CancellationToken);
            }

            // Three reconcile runs on a quiet workspace leave nothing behind.
            var list = await runtime.Notifications.ListAsync(100, unreadOnly: false, CancellationToken);
            Assert.Empty(list);
            Assert.Equal(0, await runtime.Notifications.CountUnreadAsync(CancellationToken));
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    private static string NewRootDir(string suffix)
    {
        var dir = Path.Combine(
            Path.GetTempPath(),
            $"ComptaOPN-NotifDocs-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
