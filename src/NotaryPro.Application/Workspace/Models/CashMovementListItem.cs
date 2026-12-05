using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Application.Workspace.Models;

public sealed record CashMovementListItem(
    Guid Id,
    Guid OfficeFileId,
    string OfficeFileReference,
    MovementKind Kind,
    PaymentMethod PaymentMethod,
    FundPool FundPool,
    Money Amount,
    DateOnly OccurredOn,
    string? Reference,
    string? Notes,
    MovementSettlementStatus SettlementStatus,
    string? SettlementNote,
    DateTimeOffset? SettledAtUtc,
    DateTimeOffset RecordedAtUtc)
{
    public bool IsSettlementConfirmed => SettlementStatus == MovementSettlementStatus.Confirmed;
}
