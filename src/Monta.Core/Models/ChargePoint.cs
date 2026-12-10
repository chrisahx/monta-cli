namespace Monta.Core.Models;

public sealed record ChargePoint
{
    public long Id { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? Name { get; init; }
    public string? SerialNumber { get; init; }
    public string? Visibility { get; init; }
    public string? State { get; init; }
    public string? Type { get; init; }
    public string? Note { get; init; }
    public decimal? MaxKw { get; init; }
    public decimal? LastMeterReadingKwh { get; init; }
    public bool? CablePluggedIn { get; init; }
    public string? BrandName { get; init; }
    public string? ModelName { get; init; }
    public string? FirmwareVersion { get; init; }
    public Location? Location { get; init; }
    public IReadOnlyList<Connector>? Connectors { get; init; }
}

public sealed record Connector(string Identifier, string Name);

public sealed record Location(Coordinates? Coordinates, Address? Address);

public sealed record Coordinates(decimal Latitude, decimal Longitude);

public sealed record Address(
    string Address1,
    string? Address2,
    string? Address3,
    string Zip,
    string City,
    string Country
);
