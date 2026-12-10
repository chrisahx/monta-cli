namespace Monta.Core.Models;

public sealed record WalletTransaction(
    long Id,
    string State,
    string? Note,
    string? Summary,
    decimal FromAmount,
    Currency FromCurrency,
    long? FromWalletId,
    decimal ToAmount,
    Currency ToCurrency,
    long? ToWalletId,
    decimal ExchangeRate,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? CompletedAt
);
