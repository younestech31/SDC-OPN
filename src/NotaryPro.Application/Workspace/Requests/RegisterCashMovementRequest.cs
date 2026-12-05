using NotaryPro.Domain.Treasury;

namespace NotaryPro.Application.Workspace.Requests;

public sealed record RegisterCashMovementRequest(
    Guid OfficeFileId,
    MovementKind Kind,
    PaymentMethod PaymentMethod,
    FundPool FundPool,
    decimal AmountInDinars,
    DateOnly OccurredOn,
    string? Reference,
    string? Notes);
