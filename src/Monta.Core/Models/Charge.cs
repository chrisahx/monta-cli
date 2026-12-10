namespace Monta.Core.Models;

public sealed record Charge
{
    public long Id { get; init; }
    public long? ChargePointId { get; init; }
    public string? HumanReadableId { get; init; }
    public string? State { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? CablePluggedInAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? StoppedAt { get; init; }
    public DateTimeOffset? FullyChargedAt { get; init; }
    public DateTimeOffset? FailedAt { get; init; }
    public DateTimeOffset? TimeoutAt { get; init; }
    public decimal? ConsumedKwh { get; init; }
    public decimal? KwhLimit { get; init; }
    public decimal? StartMeterKwh { get; init; }
    public decimal? EndMeterKwh { get; init; }
    public decimal? Cost { get; init; }
    public Currency? Currency { get; init; }
    public decimal? Price { get; init; }
    public decimal? PriceLimit { get; init; }
    public decimal? AveragePricePerKwh { get; init; }
    public decimal? AverageCo2PerKwh { get; init; }
    public decimal? AverageRenewablePerKwh { get; init; }
    public string? FailureReason { get; init; }
    public string? StopReason { get; init; }
    public string? Note { get; init; }
    public StateOfCharge? Soc { get; init; }
    public decimal? SocLimit { get; init; }
}

public sealed record Currency(string Identifier, string Name, int? Decimals);

public sealed record StateOfCharge(decimal Percentage, string Source);

public sealed record ChargeConsumption(
    long ChargeId,
    long ConsumptionPeriodSizeInSeconds,
    IReadOnlyList<ConsumptionInterval>? KwhConsumption
);

public sealed record ConsumptionInterval(DateTimeOffset Time, decimal? Value);
