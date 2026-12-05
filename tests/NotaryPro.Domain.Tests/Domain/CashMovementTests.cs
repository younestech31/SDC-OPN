using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Domain.Tests.Domain;

public sealed class CashMovementTests
{
    [Fact]
    public void Create_RecordsTheMovementWithoutAssumingSettlement()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cheque,
            FundPool.ThirdParty,
            Money.FromDinars(1000m),
            new DateOnly(2026, 12, 2),
            "CHECK-001",
            null,
            DateTimeOffset.UtcNow);

        Assert.Equal(Money.FromDinars(1000m), movement.Amount);
        Assert.Equal(PaymentMethod.Cheque, movement.PaymentMethod);
        Assert.Equal(FundPool.ThirdParty, movement.FundPool);
        Assert.Equal(MovementSettlementStatus.Pending, movement.SettlementStatus);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveAmounts(decimal dinars)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cash,
            FundPool.Office,
            Money.FromDinars(dinars),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ConfirmSettlement_RequiresEvidenceAndMakesTheMovementFinal()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(), MovementKind.Receipt, PaymentMethod.Cheque, FundPool.ThirdParty,
            Money.FromDinars(500m), new DateOnly(2026, 12, 2), "CHEQUE-002", null,
            DateTimeOffset.Parse("2026-12-02T10:00:00Z"));

        movement.ConfirmSettlement("BANK-DEP-001", DateTimeOffset.Parse("2026-12-03T08:00:00Z"));

        Assert.Equal(MovementSettlementStatus.Confirmed, movement.SettlementStatus);
        Assert.Equal("BANK-DEP-001", movement.SettlementNote);
        Assert.Equal(DateTimeOffset.Parse("2026-12-03T08:00:00Z"), movement.SettledAtUtc);
        Assert.Throws<InvalidOperationException>(() =>
            movement.RejectSettlement("رفض لاحق", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void RejectSettlement_RequiresAReasonAndMakesTheMovementFinal()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(), MovementKind.Expense, PaymentMethod.Cash, FundPool.Office,
            Money.FromDinars(50m), new DateOnly(2026, 12, 2), null, null, DateTimeOffset.UtcNow);

        movement.RejectSettlement("المستند غير متوفر", DateTimeOffset.UtcNow);

        Assert.Equal(MovementSettlementStatus.Rejected, movement.SettlementStatus);
        Assert.Equal("المستند غير متوفر", movement.SettlementNote);
        Assert.Throws<InvalidOperationException>(() =>
            movement.ConfirmSettlement("REF-1", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ConfirmSettlement_RejectsAnEmptyEvidenceReference()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(), MovementKind.Receipt, PaymentMethod.Cash, FundPool.Office,
            Money.FromDinars(5m), new DateOnly(2026, 12, 2), null, null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => movement.ConfirmSettlement("  ", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ConfirmSettlement_InvalidTimestampDoesNotPartiallyMutateMovement()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(), MovementKind.Receipt, PaymentMethod.Cash, FundPool.Office,
            Money.FromDinars(10m), new DateOnly(2026, 12, 2), null, null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() =>
            movement.ConfirmSettlement("REF-VALID", DateTimeOffset.MinValue));

        Assert.Equal(MovementSettlementStatus.Pending, movement.SettlementStatus);
        Assert.Null(movement.SettlementNote);
        Assert.Null(movement.SettledAtUtc);
    }

    [Fact]
    public void RejectSettlement_InvalidTimestampDoesNotPartiallyMutateMovement()
    {
        var movement = CashMovement.Create(
            Guid.NewGuid(), MovementKind.Expense, PaymentMethod.Cash, FundPool.Office,
            Money.FromDinars(10m), new DateOnly(2026, 12, 2), null, null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() =>
            movement.RejectSettlement("سبب صالح", DateTimeOffset.MinValue));

        Assert.Equal(MovementSettlementStatus.Pending, movement.SettlementStatus);
        Assert.Null(movement.SettlementNote);
        Assert.Null(movement.SettledAtUtc);
    }

    [Fact]
    public void Create_RejectsUndefinedFundPool()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CashMovement.Create(
            Guid.NewGuid(),
            MovementKind.Receipt,
            PaymentMethod.Cash,
            (FundPool)99,
            Money.FromDinars(10m),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_RequiresAnOfficeFile()
    {
        Assert.Throws<ArgumentException>(() => CashMovement.Create(
            Guid.Empty,
            MovementKind.Receipt,
            PaymentMethod.Cash,
            FundPool.Office,
            Money.FromDinars(10m),
            new DateOnly(2026, 12, 2),
            null,
            null,
            DateTimeOffset.UtcNow));
    }
}
