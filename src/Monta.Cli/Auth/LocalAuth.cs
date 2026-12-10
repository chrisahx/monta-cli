using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Monta.Cli.Storage;
using Monta.Core;
using Monta.Core.Models;

namespace Monta.Cli.Auth;

internal sealed class LoginRequiredException(string message) : Exception(message);

internal sealed record AuthStatus(
    string State,
    DateTimeOffset? AccessExpiresAt = null,
    DateTimeOffset? RefreshExpiresAt = null,
    long? LatestChargeId = null,
    long? LatestChargePointId = null,
    string? KeyProvider = null,
    AuthWarning[]? Warnings = null
);

internal sealed record AuthWarning(string Code, string Message);

internal sealed class LocalAuth(
    MontaAuthClient auth,
    LocalStore store,
    TimeProvider clock,
    Func<string, string?> environment,
    INativeTokenStore? nativeStore = null
) : IMontaTokenProvider
{
    private readonly TokenKeys _keys = new(environment, store.DatabasePath, nativeStore);
    private string? EnvironmentToken =>
        environment("MONTA_ACCESS_TOKEN") is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
    internal bool IsStateless => EnvironmentToken is not null;

    internal async Task<AuthStatus> LoginAsync(
        string clientId,
        string clientSecret,
        CancellationToken ct
    )
    {
        if (IsStateless)
            throw new LoginRequiredException(
                "Unset MONTA_ACCESS_TOKEN before saving a local login."
            );

        await using var stateLock = await store.LockAsync(ct);
        await using var db = await store.OpenAsync(ct);
        var entry = await db.Credentials.SingleOrDefaultAsync(ct);
        if (await db.KeyCleanups.AnyAsync(ct))
            throw new LoginRequiredException(
                "Retry monta auth logout to finish key cleanup before login."
            );
        var (provider, key) = KeyForLogin(entry);
        MontaTokens tokens;
        try
        {
            tokens = await auth.GetTokenAsync(clientId, clientSecret, ct);
            RequireUsableTokenSet(tokens);
            if (entry is null)
                db.Credentials.Add(
                    new Credential
                    {
                        KeyProvider = provider,
                        EncryptedTokens = TokenCipher.Encrypt(tokens, key),
                    }
                );
            else
                UpdateTokens(entry, tokens, key);
            // Do not retain a previous account's recovery pointer after login.
            db.LatestCharges.RemoveRange(await db.LatestCharges.ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
        return DescribeLogin(tokens, provider, entry is null);
    }

    private static AuthStatus DescribeLogin(
        MontaTokens tokens,
        KeyProvider provider,
        bool firstLogin
    ) =>
        Describe(tokens, "local") with
        {
            KeyProvider = provider.ToString().ToLowerInvariant(),
            Warnings =
                firstLogin && provider == KeyProvider.File
                    ?
                    [
                        new(
                            "file_key_storage",
                            "The token key is protected by user permissions, not an OS vault. Anyone obtaining both the key and database can decrypt saved tokens."
                        ),
                    ]
                    : null,
        };

    private (KeyProvider Provider, byte[] Key) KeyForLogin(Credential? entry)
    {
        if (entry is null)
            return _keys.Select();
        var key = _keys.Load(entry.KeyProvider);
        try
        {
            _ = Decrypt(entry, key);
            return (entry.KeyProvider, key);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    internal async Task<AuthStatus> StatusAsync(CancellationToken ct)
    {
        if (IsStateless)
            return new("environment");

        await using var stateLock = await store.LockAsync(ct);
        await using var db = await store.OpenAsync(ct);
        var entry = await db.Credentials.SingleOrDefaultAsync(ct);
        if (entry is null)
            return new("signed_out");

        var latest = await db.LatestCharges.SingleOrDefaultAsync(ct);
        var key = _keys.Load(entry.KeyProvider);
        try
        {
            var tokens = Decrypt(entry, key);
            return Describe(tokens, State(tokens, entry.RefreshPending)) with
            {
                KeyProvider = entry.KeyProvider.ToString().ToLowerInvariant(),
                LatestChargeId = latest?.ChargeId,
                LatestChargePointId = latest?.ChargePointId,
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    internal async Task<AuthStatus> LogoutAsync(CancellationToken ct)
    {
        await using var stateLock = await store.LockAsync(ct);
        await using var db = await store.OpenAsync(ct);
        var entry = await db.Credentials.SingleOrDefaultAsync(ct);
        var cleanup = await db.KeyCleanups.SingleOrDefaultAsync(ct);
        cleanup = RemoveCredential(db, entry, cleanup);
        db.LatestCharges.RemoveRange(await db.LatestCharges.ToListAsync(ct));
        // Persist cleanup intent together with removal, so a failed deletion can be retried.
        await db.SaveChangesAsync(ct);
        if (cleanup is not null)
        {
            _keys.Delete(cleanup.KeyProvider);
            db.KeyCleanups.Remove(cleanup);
            await db.SaveChangesAsync(ct);
        }
        return new(IsStateless ? "environment" : "signed_out");
    }

    private static KeyCleanup? RemoveCredential(
        LocalDatabase db,
        Credential? entry,
        KeyCleanup? cleanup
    )
    {
        if (entry is null)
            return cleanup;
        if (entry.KeyProvider != KeyProvider.External && cleanup is null)
        {
            cleanup = new KeyCleanup { KeyProvider = entry.KeyProvider };
            db.KeyCleanups.Add(cleanup);
        }
        db.Credentials.Remove(entry);
        return cleanup;
    }

    public async ValueTask<string> GetAccessTokenAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (EnvironmentToken is { } supplied)
            return supplied;

        var ct = cancellationToken;
        await using var stateLock = await store.LockAsync(ct);
        await using var db = await store.OpenAsync(ct);
        var entry = await db.Credentials.SingleOrDefaultAsync(ct)
            ?? throw new LoginRequiredException(
                "Run monta auth login or supply MONTA_ACCESS_TOKEN."
            );
        var key = _keys.Load(entry.KeyProvider);
        try
        {
            var tokens = Decrypt(entry, key);
            return AccessIsCurrent(tokens)
                ? tokens.AccessToken
                : await RefreshAsync(db, entry, tokens, key, ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private async Task<string> RefreshAsync(
        LocalDatabase db,
        Credential entry,
        MontaTokens tokens,
        byte[] key,
        CancellationToken ct
    )
    {
        if (entry.RefreshPending || RefreshExpired(tokens))
            throw new LoginRequiredException(
                "The saved refresh token is expired or may have been consumed. Run monta auth login."
            );

        // Commit before sending: after a crash or a lost response another invocation must not replay this token.
        entry.RefreshPending = true;
        await db.SaveChangesAsync(ct);
        try
        {
            var rotated = await auth.RefreshTokenAsync(tokens.RefreshToken, ct);
            RequireUsableTokenSet(rotated);
            UpdateTokens(entry, rotated, key);
            await db.SaveChangesAsync(CancellationToken.None);
            return rotated.AccessToken;
        }
        catch (MontaApiException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            // A rate-limit rejection didn't rotate the token.
            entry.RefreshPending = false;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (MontaApiException)
        {
            throw new LoginRequiredException(
                "Monta rejected refresh or its result could not be verified. Run monta auth login; refresh was not replayed."
            );
        }
    }

    private static MontaTokens Decrypt(Credential entry, byte[] key)
    {
        try
        {
            return TokenCipher.Decrypt(entry.EncryptedTokens, key);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            throw new LoginRequiredException(
                "The saved tokens could not be unlocked. Check the encryption key or log out and log in again."
            );
        }
    }

    private static void UpdateTokens(Credential entry, MontaTokens tokens, byte[] key)
    {
        entry.EncryptedTokens = TokenCipher.Encrypt(tokens, key);
        entry.RefreshPending = false;
    }

    private void RequireUsableTokenSet(MontaTokens tokens)
    {
        if (
            string.IsNullOrWhiteSpace(tokens.AccessToken)
            || string.IsNullOrWhiteSpace(tokens.RefreshToken)
            || tokens.AccessTokenExpirationDate <= clock.GetUtcNow()
            || RefreshExpired(tokens)
        )
            throw new LoginRequiredException(
                "Monta did not return a usable token set. Run monta auth login."
            );
    }

    private string State(MontaTokens tokens, bool refreshPending)
    {
        if (AccessIsCurrent(tokens))
            return "local";
        return refreshPending || RefreshExpired(tokens) ? "login_required" : "refresh_required";
    }

    private bool AccessIsCurrent(MontaTokens tokens) =>
        tokens.AccessTokenExpirationDate > clock.GetUtcNow().AddMinutes(1);

    private bool RefreshExpired(MontaTokens tokens) =>
        tokens.RefreshTokenExpirationDate <= clock.GetUtcNow();

    private static AuthStatus Describe(MontaTokens tokens, string state) =>
        new(state, tokens.AccessTokenExpirationDate, tokens.RefreshTokenExpirationDate);
}
