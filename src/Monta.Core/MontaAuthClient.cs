using Monta.Core.Models;

namespace Monta.Core;

public sealed class MontaAuthClient(HttpClient httpClient)
{
    private readonly MontaTransport _transport = new(httpClient);

    public Task<MontaTokens> GetTokenAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken = default
    ) =>
        _transport.SendAsync<MontaTokens>(
            _transport.Post("auth/token", new { clientId, clientSecret }),
            cancellationToken
        );

    public Task<MontaTokens> RefreshTokenAsync(
        string refreshToken,
        CancellationToken cancellationToken = default
    ) =>
        _transport.SendAsync<MontaTokens>(
            _transport.Post("auth/refresh", new { refreshToken }),
            cancellationToken
        );

    public async Task<MontaApplication> GetApplicationAsync(
        IMontaTokenProvider tokens,
        CancellationToken cancellationToken = default
    )
    {
        var accessToken = await tokens.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        return await _transport
            .SendAsync<MontaApplication>(
                _transport.Request(HttpMethod.Get, "auth/me", accessToken),
                cancellationToken
            )
            .ConfigureAwait(false);
    }
}
