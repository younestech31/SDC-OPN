using NotaryPro.Application.Abstractions;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Web.Documents;

/// <summary>
/// Server-side verified payload containing structured data context, legal office
/// identity, and financial metadata passed to document validators and QuestPDF renderer.
/// </summary>
public sealed record DocumentBuildPayload(
    string DocumentType,
    IReadOnlyDictionary<string, object?> Context,
    string? OfficeName = null,
    string? OfficeNotary = null,
    string? SourceEntityType = null,
    Guid? SourceEntityId = null,
    string? AccountCode = null,
    int RowCount = 0,
    PromoterPaymentBatchStatus? BatchStatus = null,
    long BatchTotalCentimes = 0,
    long BatchIncludedSumCentimes = 0,
    string? PromoterChequeNumber = null,
    OfficeDepositStatus? DepositStatus = null,
    bool HasDepositSettlement = false,
    long DepositOriginalCentimes = 0,
    long DepositTaxCentimes = 0,
    long DepositNetCentimes = 0);
