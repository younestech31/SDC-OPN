using System.Security.Cryptography;
using System.Text.Json;
using NotaryPro.Application.Abstractions;
using NotaryPro.Application.Workspace;
using NotaryPro.Web.Services;

namespace NotaryPro.Web.Documents;

public sealed record DocumentPreviewOutput(
    byte[] PdfBytes,
    string FileName,
    string DocumentType,
    Guid? TemplateId,
    Guid? TemplateVersionId,
    int TemplateVersionNumber,
    string PaperSize,
    string Orientation,
    IReadOnlyList<string> Warnings);

public sealed record IssueDocumentCommand(
    string DocumentType,
    Guid? TemplateId,
    Guid? TemplateVersionId,
    Guid? TargetId,
    string? AccountCode,
    string IdempotencyKey);

public sealed record ReviseDocumentCommand(
    Guid PriorDocumentId,
    Guid? TemplateVersionId,
    string RevisionReason,
    string IdempotencyKey);

/// <summary>
/// Orchestrates preview generation, strict validation, official PDF issuance,
/// SHA-256 integrity hashing, idempotency, and linked document revisions (DOC-02..DOC-05).
/// </summary>
public static class DocumentGenerationService
{
    public static async Task<DocumentPreviewOutput> PreviewAsync(
        UnlockedWorkspaceRuntime runtime,
        string documentType,
        Guid? templateId,
        Guid? templateVersionId,
        string? draftComponentsJson,
        string? paperSizeOverride,
        string? orientationOverride,
        Guid? targetId,
        string? accountCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        var (version, schema, effectivePaper, effectiveOrientation) = await ResolveTemplateAndSchemaAsync(
            runtime,
            documentType,
            templateId,
            templateVersionId,
            draftComponentsJson,
            paperSizeOverride,
            orientationOverride,
            officialIssue: false,
            cancellationToken);

        var payload = await DocumentContextBuilder.BuildRichAsync(
            runtime, schema.DocumentType, targetId, accountCode, cancellationToken);

        var validation = DocumentValidator.Validate(
            version, schema, payload, officialIssue: false);
        if (!validation.IsValid)
            throw new InvalidOperationException(string.Join(" ", validation.Errors));

        var now = runtime.Clock.UtcNow;
        var versionNumber = version?.VersionNumber ?? 0;
        var pdfBytes = QuestPdfDocumentRenderer.RenderPdf(
            schema,
            payload,
            new QuestPdfDocumentRenderer.RenderMetadata(
                IsOfficial: false,
                DocumentNumber: null,
                TemplateVersionNumber: versionNumber,
                GeneratedAtUtc: now,
                PaperSize: effectivePaper,
                Orientation: effectiveOrientation));

        if (version is not null)
        {
            await runtime.DocumentArchive.AppendEventAsync(
                new DocumentEventData(
                    Guid.NewGuid(),
                    IssuedDocumentId: null,
                    TemplateVersionId: version.Id,
                    DocumentEventTypes.PreviewGenerated,
                    $"معاينة {schema.DocumentType} (v{version.VersionNumber})",
                    now.ToUnixTimeMilliseconds()),
                cancellationToken);
        }

        return new DocumentPreviewOutput(
            pdfBytes,
            $"preview-{schema.DocumentType}.pdf",
            schema.DocumentType,
            version?.TemplateId,
            version?.Id,
            versionNumber,
            effectivePaper,
            effectiveOrientation,
            validation.Warnings);
    }

    public static async Task<IssuedDocumentData> IssueOfficialAsync(
        UnlockedWorkspaceRuntime runtime,
        IssueDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Trim().Length is < 8 or > 120)
            throw new InvalidOperationException("مفتاح عدم التكرار (idempotencyKey) مطلوب بين 8 و120 رمزاً.");
        var key = command.IdempotencyKey.Trim();

        // Fast idempotency check BEFORE rendering to guarantee double-submit never creates duplicates.
        var existing = await runtime.DocumentArchive.GetIssuedDocumentByIdempotencyKeyAsync(key, cancellationToken);
        if (existing is not null)
            return existing;

        var (version, schema, paper, orientation) = await ResolveTemplateAndSchemaAsync(
            runtime,
            command.DocumentType,
            command.TemplateId,
            command.TemplateVersionId,
            draftComponentsJson: null,
            paperSizeOverride: null,
            orientationOverride: null,
            officialIssue: true,
            cancellationToken);

        var approvedVersion = version
            ?? throw new InvalidOperationException("لا يوجد إصدار قالب معتمد لهذا النوع من الوثائق.");

        var payload = await DocumentContextBuilder.BuildRichAsync(
            runtime, schema.DocumentType, command.TargetId, command.AccountCode, cancellationToken);

        var validation = DocumentValidator.Validate(
            approvedVersion, schema, payload, officialIssue: true);
        if (!validation.IsValid)
            throw new InvalidOperationException(string.Join(" ", validation.Errors));

        var now = runtime.Clock.UtcNow;
        var docNumber = await runtime.DocumentArchive.AllocateNextDocumentNumberAsync(now.UtcDateTime.Year, cancellationToken);

        var pdfBytes = QuestPdfDocumentRenderer.RenderPdf(
            schema,
            payload,
            new QuestPdfDocumentRenderer.RenderMetadata(
                IsOfficial: true,
                DocumentNumber: docNumber,
                TemplateVersionNumber: approvedVersion.VersionNumber,
                GeneratedAtUtc: now,
                PaperSize: paper,
                Orientation: orientation));

        // Compute integrity digest strictly AFTER rendering final PDF bytes so
        // stored SHA-256 always equals SHA256(pdf_bytes) bit-for-bit.
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));
        var snapshotJson = JsonSerializer.Serialize(payload.Context);

        var record = new IssuedDocumentData(
            Guid.NewGuid(),
            docNumber,
            schema.DocumentType,
            approvedVersion.TemplateId,
            approvedVersion.Id,
            payload.SourceEntityType ?? string.Empty,
            payload.SourceEntityId?.ToString() ?? string.Empty,
            payload.AccountCode,
            key,
            pdfBytes,
            pdfBytes.LongLength,
            sha256,
            snapshotJson,
            IssuedDocumentStatus.Issued,
            RevisesDocumentId: null,
            RevisionReason: null,
            now.ToUnixTimeMilliseconds());

        return await runtime.DocumentArchive.IssueDocumentAtomicAsync(
            record,
            $"إصدار وثيقة رسمية {docNumber} ({schema.DocumentType} / v{approvedVersion.VersionNumber})",
            cancellationToken);
    }

    public static async Task<IssuedDocumentData> ReviseOfficialAsync(
        UnlockedWorkspaceRuntime runtime,
        ReviseDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(command);

        if (command.PriorDocumentId == Guid.Empty)
            throw new InvalidOperationException("معرّف الوثيقة الأصلية مطلوب.");
        if (string.IsNullOrWhiteSpace(command.RevisionReason) || command.RevisionReason.Trim().Length is < 3 or > 500)
            throw new InvalidOperationException("سبب التصحيح مطلوب (3 إلى 500 حرف).");
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Trim().Length is < 8 or > 120)
            throw new InvalidOperationException("مفتاح عدم التكرار (idempotencyKey) مطلوب بين 8 و120 رمزاً.");

        var key = command.IdempotencyKey.Trim();
        var existing = await runtime.DocumentArchive.GetIssuedDocumentByIdempotencyKeyAsync(key, cancellationToken);
        if (existing is not null)
            return existing;

        var prior = await runtime.DocumentArchive.GetIssuedDocumentByIdAsync(command.PriorDocumentId, cancellationToken)
            ?? throw new InvalidOperationException("الوثيقة الأصلية غير موجودة.");
        if (prior.Status != IssuedDocumentStatus.Issued)
            throw new InvalidOperationException("تم استبدال هذه الوثيقة بتصحيح سابق بالفعل؛ أنشئ التصحيح من أحدث نسخة صادرة.");

        var spec = RegulatedTemplateSchema.RequireSpec(prior.DocumentType);
        Guid? targetId = spec.RequiresTargetId && Guid.TryParse(prior.SourceEntityId, out var parsedTarget)
            ? parsedTarget
            : null;
        var accountCode = spec.RequiresAccountCode
            ? (prior.AccountCode ?? prior.SourceEntityId)
            : prior.AccountCode;

        var (version, schema, paper, orientation) = await ResolveTemplateAndSchemaAsync(
            runtime,
            prior.DocumentType,
            prior.TemplateId,
            command.TemplateVersionId,
            draftComponentsJson: null,
            paperSizeOverride: null,
            orientationOverride: null,
            officialIssue: true,
            cancellationToken);

        var approvedVersion = version
            ?? throw new InvalidOperationException("لا يوجد إصدار قالب معتمد لهذا النوع من الوثائق.");

        var payload = await DocumentContextBuilder.BuildRichAsync(
            runtime, prior.DocumentType, targetId, accountCode, cancellationToken);

        var cleanReason = command.RevisionReason.Trim();
        var validation = DocumentValidator.Validate(
            approvedVersion, schema, payload, officialIssue: true, cleanReason, isRevision: true);
        if (!validation.IsValid)
            throw new InvalidOperationException(string.Join(" ", validation.Errors));

        var now = runtime.Clock.UtcNow;
        var docNumber = await runtime.DocumentArchive.AllocateNextDocumentNumberAsync(now.UtcDateTime.Year, cancellationToken);

        var pdfBytes = QuestPdfDocumentRenderer.RenderPdf(
            schema,
            payload,
            new QuestPdfDocumentRenderer.RenderMetadata(
                IsOfficial: true,
                DocumentNumber: docNumber,
                TemplateVersionNumber: approvedVersion.VersionNumber,
                GeneratedAtUtc: now,
                PaperSize: paper,
                Orientation: orientation,
                RevisesDocumentNumber: prior.DocumentNumber,
                RevisionReason: cleanReason));

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));
        var snapshotJson = JsonSerializer.Serialize(payload.Context);

        var revisionRecord = new IssuedDocumentData(
            Guid.NewGuid(),
            docNumber,
            prior.DocumentType,
            approvedVersion.TemplateId,
            approvedVersion.Id,
            payload.SourceEntityType ?? string.Empty,
            payload.SourceEntityId?.ToString() ?? string.Empty,
            payload.AccountCode,
            key,
            pdfBytes,
            pdfBytes.LongLength,
            sha256,
            snapshotJson,
            IssuedDocumentStatus.Issued,
            RevisesDocumentId: prior.Id,
            RevisionReason: cleanReason,
            now.ToUnixTimeMilliseconds());

        return await runtime.DocumentArchive.ReviseDocumentAtomicAsync(
            prior.Id,
            revisionRecord,
            $"تصحيح الوثيقة {prior.DocumentNumber} → {docNumber}: {cleanReason}",
            cancellationToken);
    }

    private static async Task<(
        DocumentTemplateVersionData? Version,
        ParsedTemplateSchema Schema,
        string PaperSize,
        string Orientation)> ResolveTemplateAndSchemaAsync(
        UnlockedWorkspaceRuntime runtime,
        string documentType,
        Guid? templateId,
        Guid? templateVersionId,
        string? draftComponentsJson,
        string? paperSizeOverride,
        string? orientationOverride,
        bool officialIssue,
        CancellationToken cancellationToken)
    {
        var spec = RegulatedTemplateSchema.RequireSpec(documentType);

        if (!string.IsNullOrWhiteSpace(draftComponentsJson))
        {
            if (officialIssue)
                throw new InvalidOperationException("لا يُسمح بالإصدار الرسمي انطلاقاً من JSON مؤقت غير معتمد.");

            var draftSchema = RegulatedTemplateSchema.ParseAndValidate(spec.DocumentType, draftComponentsJson);
            var paper = NormalizePaper(paperSizeOverride ?? spec.DefaultPaperSize);
            var orientation = NormalizeOrientation(orientationOverride ?? spec.DefaultOrientation);
            return (null, draftSchema, paper, orientation);
        }

        DocumentTemplateVersionData? resolvedVersion = null;
        if (templateVersionId is Guid vid && vid != Guid.Empty)
        {
            resolvedVersion = await runtime.DocumentArchive.GetTemplateVersionByIdAsync(vid, cancellationToken)
                ?? throw new InvalidOperationException("إصدار القالب المحدد غير موجود.");
        }
        else if (templateId is Guid tid && tid != Guid.Empty)
        {
            if (officialIssue)
            {
                resolvedVersion = await runtime.DocumentArchive.GetLatestApprovedVersionAsync(tid, cancellationToken)
                    ?? throw new InvalidOperationException("لا يوجد إصدار معتمد لهذا القالب؛ اعتمد مسودة القالب قبل الإصدار الرسمي.");
            }
            else
            {
                var versions = await runtime.DocumentArchive.ListTemplateVersionsAsync(tid, cancellationToken);
                resolvedVersion = versions.FirstOrDefault(v => v.Status == DocumentTemplateVersionStatus.Approved)
                    ?? versions.FirstOrDefault(v => v.Status == DocumentTemplateVersionStatus.Draft)
                    ?? versions.FirstOrDefault()
                    ?? throw new InvalidOperationException("لا توجد أي نسخة محفوظة لهذا القالب.");
            }
        }
        else
        {
            resolvedVersion = await runtime.DocumentArchive.GetLatestApprovedVersionByTypeAsync(spec.DocumentType, cancellationToken)
                ?? throw new InvalidOperationException($"لا يوجد قالب معتمد مفعّل للنوع '{spec.DocumentType}'.");
        }

        var parsed = RegulatedTemplateSchema.ParseAndValidate(resolvedVersion.DocumentType, resolvedVersion.ComponentsJson);
        var effectivePaper = NormalizePaper(paperSizeOverride ?? resolvedVersion.PaperSize);
        var effectiveOrientation = NormalizeOrientation(orientationOverride ?? resolvedVersion.Orientation);
        return (resolvedVersion, parsed, effectivePaper, effectiveOrientation);
    }

    private static string NormalizePaper(string value)
    {
        var clean = value.Trim();
        return clean is "A4" or "A5" ? clean : throw new InvalidOperationException("مقاس الورق غير صالح (A4 أو A5).");
    }

    private static string NormalizeOrientation(string value)
    {
        var clean = value.Trim();
        return clean is "Portrait" or "Landscape" ? clean : throw new InvalidOperationException("اتجاه الورق غير صالح (Portrait أو Landscape).");
    }
}
