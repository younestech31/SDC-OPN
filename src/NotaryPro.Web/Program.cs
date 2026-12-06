using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.FileProviders;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web.Contracts;
using NotaryPro.Web.Hosting;
using NotaryPro.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Listen on loopback by default (SEC-01). Binding to every network interface
// requires the explicit SDC_OPN_LISTEN_NETWORK=1 opt-in; ASPNETCORE_URLS still
// overrides both when explicitly configured (Google AI Studio / Cloud Run).
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    var listenUrl = ListenConfiguration.ResolveUrl(
        Environment.GetEnvironmentVariable("PORT"),
        Environment.GetEnvironmentVariable(ListenConfiguration.NetworkFlagVariable));
    builder.WebHost.UseUrls(listenUrl);
}

builder.Services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.PropertyNameCaseInsensitive = true;
});

// Raise max request body size to 75 MB exclusively for encrypted backup upload payloads.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = 75 * 1024 * 1024;
});

const string VaultAuthRateLimitPolicy = "vault-auth";
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiErrorResponse("تم تجاوز الحد الأقصى لمحاولات التحقق من عبارة المرور؛ يرجى الانتظار دقيقة واحدة."),
            cancellationToken: token);
    };

    options.AddPolicy(VaultAuthRateLimitPolicy, httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
        return RateLimitPartition.GetFixedWindowLimiter(remoteIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

var contentRoot = builder.Environment.ContentRootPath;
// When running via `dotnet run --project src/NotaryPro.Web`, resolve repo root cleanly if dist/ lives two levels up.
var repoRoot = Directory.Exists(Path.Combine(contentRoot, "src", "NotaryPro.Domain"))
    ? contentRoot
    : Path.GetFullPath(Path.Combine(contentRoot, "..", ".."));

var configuredDbPath = Environment.GetEnvironmentVariable("COMPTA_DB_PATH");
var dbPath = string.IsNullOrWhiteSpace(configuredDbPath)
    ? Path.Combine(repoRoot, "data", "office.db")
    : Path.GetFullPath(configuredDbPath);

var configuredBackupDir = Environment.GetEnvironmentVariable("COMPTA_BACKUP_DIR");
var backupDir = string.IsNullOrWhiteSpace(configuredBackupDir)
    ? Path.Combine(Path.GetDirectoryName(dbPath) ?? Path.Combine(repoRoot, "data"), "backups")
    : Path.GetFullPath(configuredBackupDir);

builder.Services.AddSingleton(_ => new WorkspaceVaultManager(dbPath, backupDir));

var app = builder.Build();

// Security headers (kept compatible with Google AI Studio & preview iframe embedding).
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        context.Response.Headers["Pragma"] = "no-cache";
    }

    await next();
});

// Origin / CSRF guard on mutating API calls (rules in Hosting/OriginGuard — SEC-02).
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
        && !HttpMethods.IsGet(context.Request.Method)
        && !HttpMethods.IsHead(context.Request.Method)
        && !HttpMethods.IsOptions(context.Request.Method)
        && context.Request.Headers.TryGetValue("Origin", out var originValues))
    {
        var verdict = OriginGuard.Evaluate(
            originValues.ToString(),
            context.Request.Host.Value,
            context.Request.Host.Host,
            context.Request.Headers["X-Forwarded-Host"].ToString(),
            app.Environment.IsDevelopment());

        if (verdict == OriginVerdict.Malformed)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse("مصدر الطلب (Origin) غير صالح."));
            return;
        }

        if (verdict == OriginVerdict.Rejected)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse("تم رفض الطلب لحماية الجلسة من الطلبات العابرة للمواقع (CSRF)."));
            return;
        }
    }

    await next();
});

// Global API exception mapping — never leaks stack traces or raw file paths.
app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }

    try
    {
        await next();
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Client disconnected cleanly.
    }
    catch (UnauthorizedAccessException ex)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse(ex.Message));
    }
    catch (Exception ex) when (ex is KeyNotFoundException or OfficeFileNotFoundException)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse(ex.Message));
    }
    catch (SqliteException ex) when (ex.SqliteErrorCode == 26
        || ex.Message.Contains("not a database", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(
            new ApiErrorResponse("عبارة المرور غير صحيحة أو أن ملف قاعدة البيانات المشفرة غير صالح."));
    }
    catch (SqliteException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse(ex.Message));
    }
    catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse(ex.InnerException?.Message ?? ex.Message));
    }
    catch (Exception ex) when (ex is ArgumentException
        or InvalidOperationException
        or InvalidDataException
        or DuplicateOfficeFileReferenceException
        or FormatException
        or IOException)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse(ex.Message));
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled API error on {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse("حدث خطأ داخلي أثناء معالجة الطلب المحاسبي."));
    }
});

app.UseRateLimiter();

// --- Public / Vault Lifecycle Endpoints ---

app.MapGet("/api/health", (WorkspaceVaultManager vault) =>
{
    var status = vault.GetAuthStatus();
    return Results.Ok(new HealthStatusResponse(
        Status: "ok",
        Engine: "NotaryPro.Web (.NET 10 / ASP.NET Core)",
        Cipher: "SQLite3MC (SQLCipher v4)",
        SchemaVersion: SqliteOfficeDatabase.CurrentSchemaVersion,
        DatabaseExists: status.DatabaseExists,
        IsUnlocked: status.IsUnlocked));
});

app.MapGet("/api/auth/status", (WorkspaceVaultManager vault) =>
    Results.Ok(vault.GetAuthStatus()));

app.MapPost("/api/auth/init", async (
    AuthPassphraseRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var (token, runtime) = await vault.InitOrUnlockAsync(req.Passphrase, requireNewDatabase: true, ct);
    await AuditLogRecorder.TryAppendAsync(
        runtime, "auth.init", "إنشاء وفتح قاعدة بيانات مشفرة جديدة", cancellationToken: ct);
    var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, ct);
    return Results.Ok(new AuthTokenSnapshotResponse(token, snapshot));
}).RequireRateLimiting(VaultAuthRateLimitPolicy);

app.MapPost("/api/auth/unlock", async (
    AuthPassphraseRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var (token, runtime) = await vault.InitOrUnlockAsync(req.Passphrase, requireNewDatabase: false, ct);
    await AuditLogRecorder.TryAppendAsync(
        runtime, "auth.unlock", "فتح القاعدة المشفرة", cancellationToken: ct);
    var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, ct);
    return Results.Ok(new AuthTokenSnapshotResponse(token, snapshot));
}).RequireRateLimiting(VaultAuthRateLimitPolicy);

app.MapPost("/api/auth/lock", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    // Record the lock in the operations audit log while the vault is still open.
    if (vault.GetAuthStatus().IsUnlocked)
    {
        await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
        {
            await AuditLogRecorder.TryAppendAsync(
                runtime, "auth.lock", "إقفال القاعدة المشفرة", cancellationToken: token);
            return true;
        }, ct);
    }

    await vault.LockAsync(ct);
    return Results.Ok(new AuthLockResponse(Locked: true));
});

app.MapPost("/api/auth/rekey", async (
    AuthRekeyWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    await vault.RekeyAsync(req.CurrentPassphrase, req.NewPassphrase, ct);

    if (vault.GetAuthStatus().IsUnlocked)
    {
        await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
        {
            await AuditLogRecorder.TryAppendAsync(
                runtime, "auth.rekey", "إعادة تعيين عبارة مرور القاعدة المشفرة", cancellationToken: token);
            return true;
        }, ct);
    }

    return Results.Ok(new AuthRekeyResponse(Rekeyed: true));
}).RequireRateLimiting(VaultAuthRateLimitPolicy);

app.MapPost("/api/backup/restore", async (
    BackupRestoreWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var (token, restoreInfo, runtime) = await vault.RestoreFromBase64Async(req.Passphrase, req.FileBase64, ct);
    await AuditLogRecorder.TryAppendAsync(
        runtime, "auth.restore",
        $"استعادة نسخة احتياطية مشفّرة ({restoreInfo.Sha256[..12]}…)",
        cancellationToken: ct);
    var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, ct);
    return Results.Ok(new BackupRestoreResponse(token, restoreInfo, snapshot));
}).RequireRateLimiting(VaultAuthRateLimitPolicy);

// --- Authenticated Workspace API Group ---

var api = app.MapGroup("/api")
    .AddEndpointFilter(async (invocationContext, next) =>
    {
        var httpContext = invocationContext.HttpContext;
        var vault = httpContext.RequestServices.GetRequiredService<WorkspaceVaultManager>();
        var authHeader = httpContext.Request.Headers.Authorization.ToString();
        const string BearerPrefix = "Bearer ";
        var bearerToken = authHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? authHeader[BearerPrefix.Length..].Trim()
            : null;

        if (!vault.ValidateSessionToken(bearerToken))
        {
            return Results.Json(
                new ApiErrorResponse("الجلسة غير مصرح بها أو أن القاعدة المشفرة مقفلة؛ يرجى إعادة فتح القاعدة."),
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return await next(invocationContext);
    });

// Chronological operations audit: every mutating authenticated call is appended
// to the append-only audit_log table (GET/HEAD/OPTIONS are read-only, skipped).
api.AddEndpointFilter(async (invocationContext, next) =>
{
    var httpContext = invocationContext.HttpContext;
    var method = httpContext.Request.Method;
    if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        return await next(invocationContext);

    // Bell state changes (refresh/read) are ephemeral UI concerns, not
    // operations — keep them out of the financial audit trail.
    var requestPath = httpContext.Request.Path.Value ?? string.Empty;
    if (requestPath.StartsWith("/api/notifications", StringComparison.OrdinalIgnoreCase))
        return await next(invocationContext);

    var label = $"{method} {httpContext.Request.Path.Value}";
    var vault = httpContext.RequestServices.GetRequiredService<WorkspaceVaultManager>();

    try
    {
        var result = await next(invocationContext);
        await TryAuditAsync(vault, label, "Success", 200, httpContext.RequestAborted);
        return result;
    }
    catch (Exception ex) when (ex is not OperationCanceledException || !httpContext.RequestAborted.IsCancellationRequested)
    {
        await TryAuditAsync(vault, label, "Failure", 400, CancellationToken.None, ex.GetType().Name);
        throw;
    }
});

static async Task TryAuditAsync(
    WorkspaceVaultManager vault,
    string action,
    string outcome,
    int httpStatus,
    CancellationToken cancellationToken,
    string? detail = null)
{
    if (!vault.GetAuthStatus().IsUnlocked)
        return;

    try
    {
        await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
        {
            await AuditLogRecorder.TryAppendAsync(
                runtime, action, detail, outcome, httpStatus, token);
            return true;
        }, cancellationToken);
    }
    catch
    {
        // The audit trail must never break the operational call itself.
    }
}

static NotificationDto ToNotificationDto(NotificationData item) => new(
    item.Id.ToString("D"),
    item.Kind,
    item.Severity,
    item.Title,
    item.Body,
    item.EntityType,
    item.EntityId,
    item.CreatedAtUtcUnixMs,
    item.ReadAtUtcUnixMs,
    item.DueOn);

static DocumentTemplateDto ToTemplateDto(DocumentTemplateData template) => new(
    template.Id.ToString("D"),
    template.Code,
    template.Name,
    template.Category,
    template.PaperSize,
    template.Orientation,
    template.BodyHtml,
    template.IsActive,
    template.Version,
    template.CreatedAtUtcUnixMs,
    template.UpdatedAtUtcUnixMs);

static string SanitizeFileName(string value)
{
    var sanitized = new string(value.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray());
    return string.IsNullOrWhiteSpace(sanitized) ? "document" : sanitized.ToLowerInvariant();
}

api.MapPost("/backup/export", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var exported = await vault.ExportBackupAsync(ct);
    return Results.Ok(exported);
});

api.MapGet("/workspace", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var snapshot = await vault.ExecuteWithRuntimeAsync(WorkspaceSnapshotBuilder.BuildAsync, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/workspace/seed-synthetic", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        await SyntheticUatSeedService.SeedAsync(runtime, token);
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

// Office profile (printable header metadata for every MVP report).
api.MapGet("/settings/office-profile", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var profile = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.OfficeProfiles.GetAsync(token), ct);
    return Results.Ok(profile is null
        ? new OfficeProfileDto(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, 0L)
        : new OfficeProfileDto(
            profile.OfficeName, profile.NotaryName, profile.Address, profile.Wilaya,
            profile.TaxId, profile.UpdatedAtUtcUnixMs));
});

api.MapPost("/settings/office-profile", async (
    UpdateOfficeProfileWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var profile = new NotaryPro.Application.Abstractions.OfficeProfileData(
        req.OfficeName?.Trim() ?? string.Empty,
        req.NotaryName?.Trim() ?? string.Empty,
        req.Address?.Trim() ?? string.Empty,
        req.Wilaya?.Trim() ?? string.Empty,
        req.TaxId?.Trim() ?? string.Empty);

    var dto = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        await runtime.OfficeProfiles.UpsertAsync(
            profile, runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), token);
        var saved = await runtime.OfficeProfiles.GetAsync(token)
            ?? throw new InvalidOperationException("تعذر حفظ ملف المكتب.");
        return new OfficeProfileDto(
            saved.OfficeName, saved.NotaryName, saved.Address, saved.Wilaya,
            saved.TaxId, saved.UpdatedAtUtcUnixMs);
    }, ct);
    return Results.Ok(dto);
});

// Chronological operations audit log (append-only).
api.MapGet("/audit-log", async (
    int? take,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var limit = take is > 0 ? Math.Min(take.Value, 1000) : 200;
    var entries = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.AuditLog.ListAsync(limit, token), ct);
    return Results.Ok(new AuditLogListResponse(
        entries.Select(e => new AuditLogEntryDto(
            e.Id.ToString("D"),
            e.OccurredAtUtcUnixMs,
            e.Action,
            e.EntityType,
            e.EntityId,
            e.Detail,
            e.Outcome,
            e.HttpStatus)).ToArray()));
});

// Operational notifications (header bell): rule-based, deduplicated, read-state
// tracking. Refresh recomputes the active set from live workspace data.
api.MapGet("/notifications", async (
    bool? unreadOnly,
    int? take,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var limit = take is > 0 ? Math.Min(take.Value, 500) : 100;
    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var list = await runtime.Notifications.ListAsync(limit, unreadOnly == true, token);
        var unread = await runtime.Notifications.CountUnreadAsync(token);
        return (List: list, Unread: unread);
    }, ct);
    return Results.Ok(new NotificationListResponse(
        result.List.Select(ToNotificationDto).ToArray(),
        result.Unread));
});

api.MapPost("/notifications/refresh", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var active = await NotificationEngine.ComputeActiveAsync(runtime, token);
        await runtime.Notifications.ReconcileAsync(
            active,
            runtime.Clock.UtcNow.ToUnixTimeMilliseconds(),
            cancellationToken: token);
        var list = await runtime.Notifications.ListAsync(100, unreadOnly: false, token);
        var unread = await runtime.Notifications.CountUnreadAsync(token);
        return (List: list, Unread: unread);
    }, ct);
    return Results.Ok(new NotificationListResponse(
        result.List.Select(ToNotificationDto).ToArray(),
        result.Unread));
});

api.MapPost("/notifications/{id:guid}/read", async (
    Guid id,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var marked = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.Notifications.MarkReadAsync(
            id, runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), token),
        ct);
    if (!marked)
        return Results.NotFound(new ApiErrorResponse("الإشعار غير موجود."));
    return Results.Ok(new { read = true });
});

api.MapPost("/notifications/read-all", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var count = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.Notifications.MarkAllReadAsync(
            runtime.Clock.UtcNow.ToUnixTimeMilliseconds(), token),
        ct);
    return Results.Ok(new { count });
});

// Document studio: template CRUD + render (HTML preview / DOCX export).
api.MapGet("/templates", async (WorkspaceVaultManager vault, CancellationToken ct) =>
{
    var templates = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.DocumentTemplates.ListAsync(token), ct);
    return Results.Ok(new DocumentTemplateListResponse(
        templates.Select(ToTemplateDto).ToArray()));
});

api.MapGet("/templates/{id:guid}", async (
    Guid id,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var template = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.DocumentTemplates.GetByIdAsync(id, token), ct);
    return template is null
        ? Results.NotFound(new ApiErrorResponse("القالب غير موجود."))
        : Results.Ok(ToTemplateDto(template));
});

api.MapPost("/templates", async (
    UpdateDocumentTemplateWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var code = (req.Code ?? string.Empty).Trim();
    var name = (req.Name ?? string.Empty).Trim();
    var body = req.BodyHtml ?? string.Empty;
    var category = (req.Category ?? "Statement").Trim();
    var paper = (req.PaperSize ?? "A4").Trim();
    var orientation = (req.Orientation ?? "Portrait").Trim();

    if (code.Length is < 2 or > 60 || code.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_')))
        throw new InvalidOperationException("رمز القالب يجب أن يكون حروفاً إنجليزية/أرقاماً أو شرطات (2 إلى 60 رمزاً).");
    if (name.Length is < 2 or > 160)
        throw new InvalidOperationException("اسم القالب مطلوب (2 إلى 160 حرفاً).");
    if (body.Length is 0 or > 200_000)
        throw new InvalidOperationException("محتوى القالب مطلوب (بحد أقصى 200,000 حرف).");
    if (category is not ("Statement" or "Letter" or "Report" or "Notice" or "Form"))
        throw new InvalidOperationException("فئة القالب غير صالحة.");
    if (paper is not ("A4" or "A5"))
        throw new InvalidOperationException("مقاس الورق غير صالح.");
    if (orientation is not ("Portrait" or "Landscape"))
        throw new InvalidOperationException("اتجاه الورق غير صالح.");

    var dto = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var isNew = !(Guid.TryParse(req.Id, out var existingId) && existingId != Guid.Empty);
        DocumentTemplateData current;
        if (!isNew)
        {
            var existing = await runtime.DocumentTemplates.GetByIdAsync(existingId, token)
                ?? throw new InvalidOperationException("القالب غير موجود.");
            current = existing;
        }
        else
        {
            var duplicate = await runtime.DocumentTemplates.GetByCodeAsync(code, token);
            if (duplicate is not null)
                throw new InvalidOperationException($"رمز القالب مستخدم مسبقاً: {code}.");
            current = new DocumentTemplateData(
                Guid.NewGuid(), code, name, category, paper, orientation, body,
                req.IsActive ?? true, 1,
                runtime.Clock.UtcNow.ToUnixTimeMilliseconds(),
                runtime.Clock.UtcNow.ToUnixTimeMilliseconds());
        }

        var updated = current with
        {
            Code = code,
            Name = name,
            Category = category,
            PaperSize = paper,
            Orientation = orientation,
            BodyHtml = body,
            IsActive = req.IsActive ?? current.IsActive,
            Version = isNew ? 1 : current.Version + 1,
            UpdatedAtUtcUnixMs = runtime.Clock.UtcNow.ToUnixTimeMilliseconds()
        };
        await runtime.DocumentTemplates.UpsertAsync(updated, token);
        return updated;
    }, ct);
    return Results.Ok(ToTemplateDto(dto));
});

api.MapDelete("/templates/{id:guid}", async (
    Guid id,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var deleted = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.DocumentTemplates.DeleteAsync(id, token), ct);
    return deleted
        ? Results.Ok(new { deleted = true })
        : Results.NotFound(new ApiErrorResponse("القالب غير موجود."));
});

api.MapPost("/templates/{id:guid}/render", async (
    Guid id,
    DocumentRenderWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var contextType = (req.ContextType ?? string.Empty).Trim();
    if (contextType.Length is 0 or > 60)
        throw new InvalidOperationException("نوع الوثيقة مطلوب.");

    Guid? targetId = null;
    if (!string.IsNullOrWhiteSpace(req.TargetId))
    {
        if (!Guid.TryParse(req.TargetId, out var parsed) || parsed == Guid.Empty)
            throw new InvalidOperationException("معرّف الهدف غير صالح.");
        targetId = parsed;
    }

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var template = await runtime.DocumentTemplates.GetByIdAsync(id, token)
            ?? throw new InvalidOperationException("القالب غير موجود.");
        if (!template.IsActive)
            throw new InvalidOperationException("القالب معطّل — فعّله قبل التوليد.");

        var context = await DocumentContextBuilder.BuildAsync(
            runtime, contextType, targetId, req.AccountCode, token);
        var rendered = DocumentTemplateRenderer.Render(template.BodyHtml, context);

        var format = (req.Format ?? "html").Trim().ToLowerInvariant();
        if (format == "docx")
        {
            var bytes = MinimalDocxWriter.Build(rendered, template.PaperSize, template.Orientation);
            return (Kind: "file", Html: string.Empty,
                FileName: SanitizeFileName(template.Code) + ".docx",
                Base64: Convert.ToBase64String(bytes),
                ContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                Template: template);
        }

        var page = DocumentTemplateRenderer.WrapFullPage(
            rendered, context, template.Name, template.PaperSize, template.Orientation);
        return (Kind: "html", Html: page,
            FileName: SanitizeFileName(template.Code) + ".html",
            Base64: string.Empty,
            ContentType: "text/html; charset=utf-8",
            Template: template);
    }, ct);

    return result.Kind == "file"
        ? Results.Ok(new DocumentRenderFileResponse(result.FileName, result.Base64, result.ContentType))
        : Results.Ok(new DocumentRenderHtmlResponse(result.Html, result.Template.Name, result.FileName));
});

// Attachments (schema v20, SEC-06): validated at the API layer; content lives
// inside the encrypted database so backups/restores carry it automatically.
static AttachmentDto ToAttachmentDto(AttachmentData item, bool includeContent) => new(
    item.Id.ToString("D"),
    item.LinkedType,
    item.LinkedId,
    item.FileName,
    item.ContentType,
    item.SizeBytes,
    item.Sha256,
    item.CreatedAtUtcUnixMs);

api.MapPost("/attachments", async (
    CreateAttachmentWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var validated = AttachmentValidator.Validate(
        req.LinkedType, req.LinkedId, req.FileName, req.ContentType, req.ContentBase64);

    var created = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var id = Guid.NewGuid();
        var data = new AttachmentData(
            id,
            req.LinkedType.Trim(),
            req.LinkedId.Trim(),
            validated.FileName,
            validated.ContentType,
            validated.SizeBytes,
            validated.Sha256,
            validated.Content,
            runtime.Clock.UtcNow.ToUnixTimeMilliseconds());
        await runtime.Attachments.AddAsync(data, token);
        return data;
    }, ct);

    return Results.Ok(ToAttachmentDto(created, includeContent: false));
});

api.MapGet("/attachments", async (
    string linkedType,
    string linkedId,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var list = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.Attachments.ListByLinkAsync(linkedType, linkedId, token), ct);
    return Results.Ok(new AttachmentListResponse(
        list.Select(item => ToAttachmentDto(item, includeContent: false)).ToArray()));
});

api.MapGet("/attachments/{id:guid}/content", async (
    Guid id,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var attachment = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.Attachments.GetByIdAsync(id, token), ct);
    if (attachment is null)
        return Results.NotFound(new ApiErrorResponse("المرفق غير موجود."));

    // FileName is pre-sanitized at upload; Results.File sets a safe Content-Disposition.
    return Results.File(attachment.Content, attachment.ContentType, attachment.FileName);
});

api.MapDelete("/attachments/{id:guid}", async (
    Guid id,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var deleted = await vault.ExecuteWithRuntimeAsync(
        (runtime, token) => runtime.Attachments.DeleteAsync(id, token), ct);
    return deleted
        ? Results.Ok(new AttachmentDeleteResponse(true))
        : Results.NotFound(new ApiErrorResponse("المرفق غير موجود."));
});

// 1. OPN / SDC Treasury Ledgers
api.MapPost("/ledger/entries", async (
    RegisterLedgerEntryWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var accountCode = WebInputParser.ParseRequiredEnum<TreasuryAccountCode>(req.AccountCode, "الحساب");
    var direction = WebInputParser.ParseRequiredEnum<LedgerDirection>(req.Direction, "اتجاه القيد");
    var amount = WebInputParser.ParsePositiveMoney(req.Amount, "المبلغ");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ الحركة");
    var paymentMethod = WebInputParser.ParseOptionalEnum<PaymentMethod>(req.PaymentMethod, "وسيلة الدفع");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        // MVP control: reject an operation identical to one already recorded.
        await TreasuryOperationGuard.EnsureNoDuplicateOperationAsync(
            runtime, accountCode, direction, amount, occurredOn, req.Reference, token);

        var entry = accountCode == TreasuryAccountCode.OPN
            ? await runtime.OpnLedger.RegisterPendingAsync(
                direction, amount, occurredOn, req.Reference, req.Notes, token, paymentMethod)
            : await runtime.SdcLedger.RegisterPendingAsync(
                direction, amount, occurredOn, req.Reference, req.Notes, token, paymentMethod);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(entry.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/ledger/entries/{entryId}/post", async (
    string entryId,
    PostLedgerEntryWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedId = WebInputParser.ParseRequiredGuid(entryId, "قيد الخزينة");
    if (string.IsNullOrWhiteSpace(req.EvidenceReference))
        throw new ArgumentException("مرجع الإثبات المحاسبي مطلوب لترحيل القيد.");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var inOpn = await runtime.OpnLedgerRepository.GetByIdAsync(parsedId, token);
        if (inOpn is not null)
        {
            // MVP control: a disbursement may never overdraw the posted balance.
            if (inOpn.Direction == LedgerDirection.Disbursement)
            {
                await TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.OPN, inOpn.Amount, token);
            }

            await runtime.OpnLedger.PostAsync(parsedId, req.EvidenceReference, token);
        }
        else
        {
            var inSdc = await runtime.SdcLedgerRepository.GetByIdAsync(parsedId, token);
            if (inSdc is null)
                throw new KeyNotFoundException("قيد الخزينة المطلوب غير موجود في OPN أو SDC.");

            if (inSdc.Direction == LedgerDirection.Disbursement)
            {
                await TreasuryOperationGuard.EnsureDisbursementCoveredAsync(
                    runtime, TreasuryAccountCode.SDC, inSdc.Amount, token);
            }

            await runtime.SdcLedger.PostAsync(parsedId, req.EvidenceReference, token);
        }

        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

// 2. Treasury Statements & Manual 1:1 Reconciliation
api.MapPost("/reconciliation/statements", async (
    CreateStatementWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var accountCode = WebInputParser.ParseRequiredEnum<TreasuryAccountCode>(req.AccountCode, "الحساب");
    var periodStart = WebInputParser.ParseRequiredDate(req.PeriodStart, "بداية الفترة");
    var periodEnd = WebInputParser.ParseRequiredDate(req.PeriodEnd, "نهاية الفترة");
    var opening = WebInputParser.ParseSignedMoney(req.OpeningBalance, "الرصيد الافتتاحي");
    var closing = WebInputParser.ParseSignedMoney(req.ClosingBalance, "الرصيد الختامي");
    if (string.IsNullOrWhiteSpace(req.Reference))
        throw new ArgumentException("مرجع كشف الحساب مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var stmt = await runtime.Reconciliation.CreateStatementAsync(
            accountCode, req.Reference, periodStart, periodEnd, opening, closing, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(stmt.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/reconciliation/statements/{statementId}/lines", async (
    string statementId,
    AddStatementLineWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedStmtId = WebInputParser.ParseRequiredGuid(statementId, "كشف الحساب");
    var direction = WebInputParser.ParseRequiredEnum<LedgerDirection>(req.Direction, "اتجاه سطر الكشف");
    var amount = WebInputParser.ParsePositiveMoney(req.Amount, "مبلغ السطر");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ السطر");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var line = await runtime.Reconciliation.AddStatementLineAsync(
            parsedStmtId, direction, amount, occurredOn, req.Reference, req.Description, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(line.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/reconciliation/lines/{statementLineId}/match", async (
    string statementLineId,
    MatchStatementLineWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedLineId = WebInputParser.ParseRequiredGuid(statementLineId, "سطر الكشف");
    var parsedEntryId = WebInputParser.ParseRequiredGuid(req.LedgerEntryId, "قيد الدفتر المرحل");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        await runtime.Reconciliation.MatchStatementLineAsync(parsedLineId, parsedEntryId, token);
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

// 3. Directory Parties & File Roles
api.MapPost("/parties", async (
    CreatePartyWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var partyType = WebInputParser.ParseRequiredEnum<PartyType>(req.PartyType, "نوع الطرف");
    if (string.IsNullOrWhiteSpace(req.DisplayName))
        throw new ArgumentException("اسم الطرف مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var party = await runtime.ClientSubledger.CreateClientAsync(req.DisplayName, partyType, req.Notes, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(party.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/party-file-roles", async (
    AssignPartyFileRoleWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var partyId = WebInputParser.ParseRequiredGuid(req.PartyId, "الطرف");
    var fileId = WebInputParser.ParseRequiredGuid(req.OfficeFileId, "ملف التوثيق");
    var role = WebInputParser.ParseRequiredEnum<PartyFileRoleType>(req.Role, "الدور في الملف");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var created = await runtime.PartyFileRoles.AddRoleAsync(partyId, fileId, role, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(created.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

// 4. SDC Client Subledger & Allocation Holds
api.MapPost("/subledger/entries", async (
    RecordSdcClientEntryWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var entryType = WebInputParser.ParseRequiredEnum<SdcClientLedgerEntryType>(req.EntryType, "نوع قيد دفتر الزبائن");
    var partyId = WebInputParser.ParseRequiredGuid(req.PartyId, "الزبون");
    var sourceId = WebInputParser.ParseRequiredGuid(req.SourceLedgerEntryId, "قيد الخزينة المصدر");
    var amount = WebInputParser.ParsePositiveMoney(req.Amount, "المبلغ");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ القيد");
    var officeFileId = WebInputParser.ParseOptionalGuid(req.OfficeFileId, "ملف التوثيق");
    var promoterId = WebInputParser.ParseOptionalGuid(req.PromoterPartyId, "المرقي العقاري");
    var rightsHolderId = WebInputParser.ParseOptionalGuid(req.RightsHolderPartyId, "صاحب الحقوق");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var entry = entryType switch
        {
            SdcClientLedgerEntryType.Allocation => await runtime.ClientSubledger.AllocateReceiptAsync(
                partyId, sourceId, amount, occurredOn, req.Reference, req.Notes, token,
                officeFileId, promoterId, rightsHolderId, req.ProjectReference, req.PropertyUnitReference),
            SdcClientLedgerEntryType.Payment => await runtime.ClientSubledger.RecordPaymentAsync(
                partyId, sourceId, amount, occurredOn, req.Reference, req.Notes, token,
                officeFileId, promoterId, rightsHolderId, req.ProjectReference, req.PropertyUnitReference),
            _ => throw new ArgumentException("استخدم مسار التصحيح العكسي لإنشاء قيد عكسي.")
        };
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(entry.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/subledger/entries/{originalEntryId}/reverse", async (
    string originalEntryId,
    ReverseSdcClientEntryWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedOriginalId = WebInputParser.ParseRequiredGuid(originalEntryId, "القيد الأصلي");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ القيد العكسي");
    if (string.IsNullOrWhiteSpace(req.Notes))
        throw new ArgumentException("سبب التصحيح العكسي إلزامي.");
    var partialAmount = string.IsNullOrWhiteSpace(req.Amount)
        ? null
        : (NotaryPro.Domain.ValueObjects.Money?)WebInputParser.ParsePositiveMoney(req.Amount, "مبلغ التصحيح الجزئي");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var original = await runtime.ClientSubledgerRepository.GetClientLedgerEntryAsync(parsedOriginalId, token)
            ?? throw new KeyNotFoundException("القيد الأصلي المطلوب تصحيحه غير موجود.");
        var reversalAmount = partialAmount ?? original.Amount;
        var reversal = await runtime.ClientSubledger.CorrectEntryAsync(
            parsedOriginalId, reversalAmount, occurredOn, req.Notes, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(reversal.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/subledger/holds", async (
    CreateSdcHoldWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var sourceId = WebInputParser.ParseRequiredGuid(req.SourceLedgerEntryId, "مقبوض SDC");
    var amount = WebInputParser.ParsePositiveMoney(req.Amount, "المبلغ المجمّد");
    if (string.IsNullOrWhiteSpace(req.Reason))
        throw new ArgumentException("سبب التجميد مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var hold = await runtime.ClientSubledger.HoldReceiptAsync(sourceId, amount, req.Reason, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(hold.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/subledger/holds/{holdId}/release", async (
    string holdId,
    ReleaseSdcHoldWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedHoldId = WebInputParser.ParseRequiredGuid(holdId, "التجميد");
    var amount = WebInputParser.ParsePositiveMoney(req.Amount, "المبلغ المحرّر");
    if (string.IsNullOrWhiteSpace(req.Reason))
        throw new ArgumentException("سبب التحرير مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var release = await runtime.ClientSubledger.ReleaseHoldAsync(parsedHoldId, amount, req.Reason, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(release.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

// 5. Incoming Bank Loan Cheques
api.MapPost("/loan-cheques", async (
    RegisterLoanChequeWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var bankId = WebInputParser.ParseRequiredGuid(req.BankPartyId, "البنك الممول");
    var borrowerId = WebInputParser.ParseRequiredGuid(req.BorrowerPartyId, "المقترض");
    var officeFileId = WebInputParser.ParseRequiredGuid(req.OfficeFileId, "ملف التوثيق");
    var promoterId = WebInputParser.ParseOptionalGuid(req.PromoterPartyId, "المرقي العقاري");
    var chequeDate = WebInputParser.ParseRequiredDate(req.ChequeDate, "تاريخ الشيك");
    var approved = WebInputParser.ParsePositiveMoney(req.ApprovedLoanAmount, "مبلغ القرض الموافق عليه");
    var released = WebInputParser.ParsePositiveMoney(req.ReleasedLoanAmount, "مبلغ القرض المحرّر");
    var chequeAmount = WebInputParser.ParsePositiveMoney(req.ChequeAmount, "مبلغ الشيك");
    if (string.IsNullOrWhiteSpace(req.ChequeNumber))
        throw new ArgumentException("رقم شيك القرض مطلوب.");
    if (string.IsNullOrWhiteSpace(req.LoanReference))
        throw new ArgumentException("مرجع اتفاقية القرض مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var cheque = await runtime.IncomingLoanCheques.RegisterAsync(
            bankId,
            req.ChequeNumber,
            chequeDate,
            approved,
            released,
            chequeAmount,
            borrowerId,
            officeFileId,
            promoterId,
            req.LoanReference,
            req.ProjectReference,
            req.PropertyUnitReference,
            receiptReference: null,
            cancellationToken: token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(cheque.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/loan-cheques/{chequeId}/events", async (
    string chequeId,
    RecordLoanChequeEventWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedChequeId = WebInputParser.ParseRequiredGuid(chequeId, "شيك القرض");
    var eventType = WebInputParser.ParseRequiredEnum<IncomingLoanChequeEventType>(req.EventType, "حدث الشيك");
    var sdcEntryId = WebInputParser.ParseOptionalGuid(req.SdcLedgerEntryId, "قيد مقبوض SDC");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var ev = await runtime.IncomingLoanCheques.RecordEventAsync(
            parsedChequeId, eventType, req.Reference, req.Notes, sdcEntryId, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(ev.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

// 6. Office Deposits, Tax Verification & Settlements
api.MapPost("/deposits", async (
    RegisterDepositWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var accountCode = WebInputParser.ParseRequiredEnum<TreasuryAccountCode>(req.AccountCode, "حساب الوديعة");
    var fileId = WebInputParser.ParseRequiredGuid(req.OfficeFileId, "ملف التوثيق");
    var depositorId = WebInputParser.ParseRequiredGuid(req.DepositorPartyId, "المودِع");
    var rightsHolderId = WebInputParser.ParseRequiredGuid(req.RightsHolderPartyId, "صاحب الحقوق");
    var beneficiaryId = WebInputParser.ParseOptionalGuid(req.BeneficiaryPartyId, "المستفيد");
    var originalAmount = WebInputParser.ParsePositiveMoney(req.OriginalAmount, "مبلغ الوديعة");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ الوديعة");
    var sourceEntryId = WebInputParser.ParseOptionalGuid(req.SourceLedgerEntryId, "مقبوض SDC المصدر");
    if (string.IsNullOrWhiteSpace(req.Reference))
        throw new ArgumentException("مرجع الوديعة مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var deposit = await runtime.OfficeDeposits.RegisterDepositAsync(
            accountCode,
            fileId,
            depositorId,
            rightsHolderId,
            beneficiaryId,
            originalAmount,
            occurredOn,
            req.Reference,
            req.Notes,
            token,
            sourceEntryId);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(deposit.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/deposits/{depositId}/verify-tax", async (
    string depositId,
    VerifyTaxWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedDepositId = WebInputParser.ParseRequiredGuid(depositId, "الوديعة");
    var taxOfficeId = WebInputParser.ParseRequiredGuid(req.TaxOfficePartyId, "قباضة الضرائب");
    var docDate = WebInputParser.ParseRequiredDate(req.DocumentDate, "تاريخ الوثيقة الجبائية");
    var debtAmount = WebInputParser.ParseNonNegativeMoney(req.DocumentedDebtAmount, "الدين الجبائي الموثّق");
    if (string.IsNullOrWhiteSpace(req.DocumentReference))
        throw new ArgumentException("مرجع شهادة التحقق الجبائي مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var verification = await runtime.TaxVerifications.RegisterAsync(
            parsedDepositId, req.DocumentReference, docDate, taxOfficeId, debtAmount, req.Notes, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(verification.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/deposits/{depositId}/prepare-settlement", async (
    string depositId,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedDepositId = WebInputParser.ParseRequiredGuid(depositId, "الوديعة");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var settlement = await runtime.DepositSettlements.PrepareAsync(parsedDepositId, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(settlement.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/settlement-cheques/{chequeId}/events", async (
    string chequeId,
    RecordSettlementChequeEventWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedChequeId = WebInputParser.ParseRequiredGuid(chequeId, "شيك التسوية");
    var eventType = WebInputParser.ParseRequiredEnum<DepositSettlementChequeEventType>(req.EventType, "حدث شيك التسوية");
    var chequeDate = WebInputParser.ParseOptionalDate(req.ChequeDate, "تاريخ الشيك");
    var ledgerEntryId = WebInputParser.ParseOptionalGuid(req.TreasuryLedgerEntryId, "قيد المصروف المرحّل");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var ev = await runtime.DepositSettlements.RecordChequeEventAsync(
            parsedChequeId,
            eventType,
            runtime.Clock.UtcNow,
            req.ChequeNumber,
            chequeDate,
            req.EvidenceReference,
            req.Notes,
            ledgerEntryId,
            token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(ev.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

// 7. Promoter Payment Eligibility, Batches, Consolidated Cheques & Official Report
api.MapPost("/promoter/eligibility", async (
    ExtractPromoterEligibilityWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var promoterId = WebInputParser.ParseRequiredGuid(req.PromoterPartyId, "المرقي العقاري");
    var start = WebInputParser.ParseRequiredDate(req.PeriodStart, "بداية الفترة");
    var end = WebInputParser.ParseRequiredDate(req.PeriodEnd, "نهاية الفترة");

    var eligibility = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var raw = await runtime.PromoterEligibility.GetCandidatesAsync(promoterId, start, end, token);
        return WorkspaceSnapshotBuilder.MapEligibility(raw);
    }, ct);
    return Results.Ok(new PromoterEligibilityEnvelope(eligibility));
});

api.MapPost("/promoter/batches", async (
    CreatePromoterBatchWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var promoterId = WebInputParser.ParseRequiredGuid(req.PromoterPartyId, "المرقي العقاري");
    var start = WebInputParser.ParseRequiredDate(req.PeriodStart, "بداية الفترة");
    var end = WebInputParser.ParseRequiredDate(req.PeriodEnd, "نهاية الفترة");

    HashSet<Guid>? selectedIds = null;
    if (req.SelectedCandidateKeys is { Count: > 0 })
    {
        selectedIds = req.SelectedCandidateKeys
            .Select(WebInputParser.ParseCandidateKeyGuid)
            .ToHashSet();
    }

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var batch = await runtime.PromoterBatches.CreateDraftAsync(promoterId, start, end, selectedIds, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(batch.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/promoter/batches/{batchId}/review-line", async (
    string batchId,
    ReviewPromoterBatchLineWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedBatchId = WebInputParser.ParseRequiredGuid(batchId, "دفعة المرقي");
    var parsedLineId = WebInputParser.ParseRequiredGuid(req.LineId, "سطر الدفعة");
    var decision = WebInputParser.ParseRequiredEnum<PromoterPaymentBatchLineDecision>(req.Decision, "قرار المراجعة");
    var proposedAmount = string.IsNullOrWhiteSpace(req.ProposedAmount)
        ? null
        : (NotaryPro.Domain.ValueObjects.Money?)WebInputParser.ParsePositiveMoney(req.ProposedAmount, "المبلغ المقترح");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        long proposedCentimes;
        if (decision != PromoterPaymentBatchLineDecision.Included)
        {
            proposedCentimes = 0L;
        }
        else if (proposedAmount is NotaryPro.Domain.ValueObjects.Money explicitMoney)
        {
            proposedCentimes = explicitMoney.Centimes;
        }
        else
        {
            var batch = await runtime.PromoterBatches.GetAsync(parsedBatchId, token)
                ?? throw new KeyNotFoundException("دفعة المرقي غير موجودة.");
            var line = batch.Lines.SingleOrDefault(l => l.Id == parsedLineId)
                ?? throw new KeyNotFoundException("سطر دفعة المرقي غير موجود.");
            proposedCentimes = line.AvailableAtDraftCentimes;
        }

        await runtime.PromoterBatches.ReviewLineAsync(parsedBatchId, parsedLineId, decision, proposedCentimes, req.Reason, token);
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/promoter/batches/{batchId}/approve", async (
    string batchId,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedBatchId = WebInputParser.ParseRequiredGuid(batchId, "دفعة المرقي");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        await runtime.PromoterBatches.ApproveAsync(parsedBatchId, token);
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/promoter/batches/{batchId}/cancel", async (
    string batchId,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedBatchId = WebInputParser.ParseRequiredGuid(batchId, "دفعة المرقي");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        await runtime.PromoterBatches.CancelDraftAsync(parsedBatchId, token);
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/promoter/batches/{batchId}/issue-cheque", async (
    string batchId,
    IssuePromoterChequeWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedBatchId = WebInputParser.ParseRequiredGuid(batchId, "دفعة المرقي");
    var chequeDate = WebInputParser.ParseRequiredDate(req.ChequeDate, "تاريخ الشيك");
    if (string.IsNullOrWhiteSpace(req.ChequeNumber))
        throw new ArgumentException("رقم شيك المرقي مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var cheque = await runtime.PromoterCheques.IssueAsync(parsedBatchId, req.ChequeNumber, chequeDate, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(cheque.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/promoter/cheques/{chequeId}/events", async (
    string chequeId,
    RecordPromoterChequeEventWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedChequeId = WebInputParser.ParseRequiredGuid(chequeId, "شيك المرقي");
    var eventType = WebInputParser.ParseRequiredEnum<PromoterPaymentChequeEventType>(req.EventType, "حدث الشيك");
    var ledgerEntryId = WebInputParser.ParseOptionalGuid(req.TreasuryLedgerEntryId, "قيد المصروف المرحّل");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var ev = await runtime.PromoterCheques.RecordLifecycleEventByChequeIdAsync(
            parsedChequeId, eventType, req.EvidenceReference, req.Notes, ledgerEntryId, token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(ev.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapGet("/promoter/batches/{batchId}/report", async (
    string batchId,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedBatchId = WebInputParser.ParseRequiredGuid(batchId, "دفعة المرقي");

    var reportDto = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var report = await runtime.PromoterCheques.GetReportAsync(parsedBatchId, token);
        return await WorkspaceSnapshotBuilder.BuildReportDtoAsync(runtime, report, token);
    }, ct);
    return Results.Ok(new PromoterReportEnvelope(reportDto));
});

// 8. Office Files, Preliminary Cash Movements & Legacy Parties
api.MapPost("/files", async (
    CreateFileWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var openedOn = WebInputParser.ParseRequiredDate(req.OpenedOn, "تاريخ فتح الملف");
    if (string.IsNullOrWhiteSpace(req.Reference) || string.IsNullOrWhiteSpace(req.Title))
        throw new ArgumentException("مرجع الملف وعنوانه مطلوبان.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var created = await runtime.Workspace.CreateFileAsync(
            new CreateOfficeFileRequest(req.Reference, req.Title, openedOn), token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(created.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/files/{fileId}/status", async (
    string fileId,
    UpdateFileStatusWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedFileId = WebInputParser.ParseRequiredGuid(fileId, "ملف التوثيق");
    var targetStatus = WebInputParser.ParseRequiredEnum<OfficeFileStatus>(req.Status, "حالة الملف");

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        _ = targetStatus switch
        {
            OfficeFileStatus.Closed => await runtime.Workspace.CloseFileAsync(parsedFileId, token),
            OfficeFileStatus.Archived => await runtime.Workspace.ArchiveFileAsync(parsedFileId, token),
            _ => throw new ArgumentException("لا يمكن إعادة فتح ملف مغلق أو مؤرشف من هذه العملية.")
        };
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/movements", async (
    RegisterMovementWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var fileId = WebInputParser.ParseRequiredGuid(req.OfficeFileId, "ملف التوثيق");
    var kind = string.Equals(req.Kind?.Trim(), "Disbursement", StringComparison.OrdinalIgnoreCase)
        ? MovementKind.Expense
        : WebInputParser.ParseRequiredEnum<MovementKind>(req.Kind, "نوع الحركة");
    var method = WebInputParser.ParseRequiredEnum<PaymentMethod>(req.PaymentMethod, "وسيلة الدفع");
    var fundPool = req.FundPool?.Trim() switch
    {
        "OfficeOwn" => FundPool.Office,
        "ClientHeld" => FundPool.ThirdParty,
        _ => WebInputParser.ParseRequiredEnum<FundPool>(req.FundPool, "وعاء الأموال")
    };
    var dinars = WebInputParser.ParsePositiveDinarsDecimal(req.Amount, "المبلغ");
    var occurredOn = WebInputParser.ParseRequiredDate(req.OccurredOn, "تاريخ الحركة");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var movement = await runtime.Workspace.RegisterMovementAsync(
            new RegisterCashMovementRequest(fileId, kind, method, fundPool, dinars, occurredOn, req.Reference, req.Notes),
            token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(movement.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

api.MapPost("/movements/{movementId}/settle", async (
    string movementId,
    SettleMovementWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var parsedMovementId = WebInputParser.ParseRequiredGuid(movementId, "الحركة التمهيدية");
    var targetStatus = WebInputParser.ParseRequiredEnum<MovementSettlementStatus>(req.Status, "حالة التسوية");
    var noteText = string.IsNullOrWhiteSpace(req.Note) ? "تسوية ميدانية موثقة" : req.Note.Trim();

    var snapshot = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        _ = targetStatus switch
        {
            MovementSettlementStatus.Confirmed => await runtime.Workspace.ConfirmSettlementAsync(parsedMovementId, noteText, token),
            MovementSettlementStatus.Rejected => await runtime.Workspace.RejectSettlementAsync(parsedMovementId, noteText, token),
            _ => throw new ArgumentException("حالة التسوية المطلوبة غير صالحة.")
        };
        return await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
    }, ct);
    return Results.Ok(new SnapshotEnvelope(snapshot));
});

api.MapPost("/legacy-parties", async (
    AddLegacyPartyWebRequest req,
    WorkspaceVaultManager vault,
    CancellationToken ct) =>
{
    var fileId = WebInputParser.ParseRequiredGuid(req.OfficeFileId, "ملف التوثيق");
    var role = WebInputParser.ParseRequiredEnum<OfficePartyRole>(req.Role, "صفة الطرف");
    if (string.IsNullOrWhiteSpace(req.FullName))
        throw new ArgumentException("الاسم الكامل للطرف مطلوب.");

    var result = await vault.ExecuteWithRuntimeAsync(async (runtime, token) =>
    {
        var created = await runtime.LegacyParties.AddPartyAsync(
            new AddOfficePartyRequest(fileId, req.FullName, role), token);
        var snapshot = await WorkspaceSnapshotBuilder.BuildAsync(runtime, token);
        return new IdSnapshotEnvelope(created.Id.ToString("D"), snapshot);
    }, ct);
    return Results.Ok(result);
});

// --- Static SPA Hosting (serves compiled Vite `dist/` directly from ASP.NET Core) ---

var distPath = Path.Combine(repoRoot, "dist");
if (Directory.Exists(distPath) && File.Exists(Path.Combine(distPath, "index.html")))
{
    var fileProvider = new PhysicalFileProvider(distPath);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });
    app.MapFallback(async context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new ApiErrorResponse("مسار واجهة البرمجة غير موجود."));
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(Path.Combine(distPath, "index.html"));
    });
}
else
{
    app.MapGet("/", () => Results.Content(
        """
        <!doctype html>
        <html lang="ar" dir="rtl">
        <head><meta charset="utf-8"><title>ComptaOPN — NotaryPro.Web (.NET 10)</title></head>
        <body style="font-family:sans-serif;padding:2rem;background:#F3F5F8;color:#1F2937">
          <h1>ComptaOPN — خادم .NET 10 الموحّد يعمل بنجاح</h1>
          <p>لم يتم العثور على حزمة الواجهة المبنية (<code>dist/</code>). شغّل <code>npm run build:ui</code> لبناء الواجهة الأمامية.</p>
        </body>
        </html>
        """,
        "text/html; charset=utf-8"));
}

app.Run();

public partial class Program;
