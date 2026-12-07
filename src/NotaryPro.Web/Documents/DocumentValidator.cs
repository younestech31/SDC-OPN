using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Web.Documents;

public sealed record DocumentValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Pre-render validation gate enforcing template approval, office identity,
/// source consistency, and financial invariants before preview or official PDF issuance (DOC-04).
/// </summary>
public static class DocumentValidator
{
    public static DocumentValidationResult Validate(
        DocumentTemplateVersionData? version,
        ParsedTemplateSchema schema,
        DocumentBuildPayload payload,
        bool officialIssue,
        string? revisionReason = null,
        bool isRevision = false)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(payload);

        var errors = new List<string>();
        var warnings = new List<string>();

        if (!string.Equals(schema.DocumentType, payload.DocumentType, StringComparison.OrdinalIgnoreCase))
            errors.Add("عدم تطابق نوع الوثيقة بين القالب ومصدر البيانات.");

        if (officialIssue)
        {
            if (version is null)
                errors.Add("الإصدار الرسمي يتطلب نسخة قالب محفوظة ومعتمدة.");
            else if (version.Status != DocumentTemplateVersionStatus.Approved)
                errors.Add("لا يمكن إصدار وثيقة رسمية من نسخة قالب غير معتمدة (مسودة أو متقاعدة).");
            else if (!string.Equals(version.DocumentType, schema.DocumentType, StringComparison.OrdinalIgnoreCase))
                errors.Add("نوع الوثيقة في نسخة القالب لا يطابق نوع الوثيقة المطلوب إصدارها.");
        }
        else if (version is not null && version.Status != DocumentTemplateVersionStatus.Approved)
        {
            warnings.Add($"معاينة باستخدام نسخة غير معتمدة ({version.Status}).");
        }

        if (string.IsNullOrWhiteSpace(payload.OfficeName) || string.IsNullOrWhiteSpace(payload.OfficeNotary))
        {
            if (officialIssue)
                errors.Add("بيانات المكتب القانونية (اسم المكتب واسم الموثّق) مطلوبة قبل إصدار أي وثيقة رسمية.");
            else
                warnings.Add("ملف تعريف المكتب (اسم المكتب أو اسم الموثّق) غير مكتمل في الإعدادات.");
        }

        if (schema.Spec.RequiresTargetId && (payload.SourceEntityId is null || payload.SourceEntityId == Guid.Empty))
            errors.Add("معرّف الكيان المستهدف مطلوب لهذا النوع من الوثائق.");

        if (schema.Spec.RequiresAccountCode)
        {
            var acc = payload.AccountCode?.Trim().ToUpperInvariant();
            if (acc is not ("OPN" or "SDC"))
                errors.Add("رمز حساب الخزينة مطلوب ويجب أن يكون OPN أو SDC.");
        }

        switch (schema.DocumentType)
        {
            case "promoter-report":
                if (payload.BatchStatus is null)
                {
                    errors.Add("تعذّر العثور على دفعة المرقي المطلوبة.");
                }
                else
                {
                    if (payload.BatchStatus != PromoterPaymentBatchStatus.Approved)
                    {
                        if (officialIssue)
                            errors.Add("لا يمكن إصدار تقرير رسمي لدفعة مرقّي غير معتمدة.");
                        else
                            warnings.Add("دفعة المرقي ما تزال مسودة ولم تُعتمد بعد.");
                    }

                    if (payload.RowCount <= 0)
                    {
                        if (officialIssue)
                            errors.Add("دفعة المرقي المعتمدة لا تحتوي على أي بنود مدرجة.");
                        else
                            warnings.Add("لا توجد بنود مدرجة في الدفعة حتى الآن.");
                    }

                    if (payload.BatchStatus == PromoterPaymentBatchStatus.Approved
                        && payload.BatchTotalCentimes != payload.BatchIncludedSumCentimes)
                    {
                        errors.Add("خلل في التوازن المالي لدفعة المرقي: الإجمالي لا يطابق مجموع البنود المدرجة.");
                    }
                }
                break;

            case "deposit-notice":
                if (payload.DepositStatus is null)
                {
                    errors.Add("تعذّر العثور على الوديعة المطلوبة.");
                }
                else if (payload.DepositStatus == OfficeDepositStatus.Cancelled)
                {
                    errors.Add("لا يمكن إصدار إشعار أو معاينة لوديعة ملغاة.");
                }
                else if (payload.HasDepositSettlement
                    && payload.DepositOriginalCentimes != checked(payload.DepositTaxCentimes + payload.DepositNetCentimes))
                {
                    errors.Add("خلل في معادلة الوديعة: المبلغ الأصلي لا يساوي الضريبة الموثّقة + المبلغ الصافي.");
                }
                break;
        }

        if (isRevision)
        {
            var reasonLen = revisionReason?.Trim().Length ?? 0;
            if (reasonLen is < 3 or > 500)
                errors.Add("سبب التصحيح مطلوب لإصدار نسخة مصحّحة (3 إلى 500 حرف).");
        }

        return new DocumentValidationResult(errors.Count == 0, errors, warnings);
    }
}
