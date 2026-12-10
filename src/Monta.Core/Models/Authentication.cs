namespace Monta.Core.Models;

public sealed class MontaTokens
{
    public long? ApplicationId { get; init; }
    public long? UserId { get; init; }
    public required string AccessToken { get; init; }
    public required DateTimeOffset AccessTokenExpirationDate { get; init; }
    public required string RefreshToken { get; init; }
    public required DateTimeOffset RefreshTokenExpirationDate { get; init; }
}

public sealed record MontaApplication(
    long Id,
    long UserId,
    string Name,
    IReadOnlyList<string> Scopes,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt
);
