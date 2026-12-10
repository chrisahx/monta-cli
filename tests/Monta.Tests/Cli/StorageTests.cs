using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Monta.Cli.Auth;
using Monta.Cli.Storage;
using Monta.Core;
using Monta.Core.Models;
using static Monta.Tests.FakeHttp;

namespace Monta.Tests.Cli;

public class StorageTests
{
    [Fact]
    public void CipherUsesFreshNoncesAndRejectsTamperingOrWrongKey()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var tokens = new MontaTokens
        {
            AccessToken = "access-fixture",
            RefreshToken = "refresh-fixture",
            AccessTokenExpirationDate = DateTimeOffset.UtcNow,
            RefreshTokenExpirationDate = DateTimeOffset.UtcNow.AddDays(1),
        };
        var first = TokenCipher.Encrypt(tokens, key);
        var second = TokenCipher.Encrypt(tokens, key);
        Assert.False(first.SequenceEqual(second));
        Assert.Equal(tokens.RefreshToken, TokenCipher.Decrypt(first, key).RefreshToken);
        Assert.ThrowsAny<CryptographicException>(() =>
            TokenCipher.Decrypt(first, RandomNumberGenerator.GetBytes(32))
        );
        first[^1] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() => TokenCipher.Decrypt(first, key));
    }

    [Fact]
    public async Task MigratedDatabaseStoresOnlyCiphertextAndRotationIsSerialized()
    {
        using var harness = new CliHarness();
        SetKey(harness);
        var enteredRefresh = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var releaseRefresh = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var handler = new FakeHttp(
            async (request, ct) =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/token"))
                    return Response("tokens");
                enteredRefresh.TrySetResult();
                await releaseRefresh.Task.WaitAsync(ct);
                return RotatedTokens();
            }
        );
        using var http = new HttpClient(handler);
        var store = new LocalStore(harness.DirectoryPath);
        var first = Auth(harness, http, store);
        var second = Auth(harness, http, new LocalStore(harness.DirectoryPath));
        await first.LoginAsync("login-id", "login-secret", default);
        Assert.Equal("fixture-access", await second.GetAccessTokenAsync());
        Assert.Equal(1, handler.Attempts);

        harness.Clock.Now = harness.Clock.Now.AddMinutes(59).AddSeconds(30);
        var firstTask = first.GetAccessTokenAsync().AsTask();
        await enteredRefresh.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondTask = second.GetAccessTokenAsync().AsTask();
        Assert.False(secondTask.IsCompleted);
        releaseRefresh.SetResult();
        Assert.Equal(
            new[] { "new-access", "new-access" },
            await Task.WhenAll(firstTask, secondTask)
        );
        Assert.Equal(2, handler.Attempts);

        await using var stateLock = await store.LockAsync(default);
        await using var db = await store.OpenAsync(default);
        Assert.Equal(2, (await db.Database.GetAppliedMigrationsAsync()).Count());
        var row = await db.Credentials.SingleAsync();
        Assert.False(row.RefreshPending);
        var stored = TokenCipher.Decrypt(
            row.EncryptedTokens,
            Convert.FromBase64String(harness.Environment["MONTA_ENCRYPTION_KEY"])
        );
        Assert.Equal("new-refresh", stored.RefreshToken);
        var rawDb = File.ReadAllBytes(Path.Combine(harness.DirectoryPath, "monta.db"));
        Assert.DoesNotContain("new-access", System.Text.Encoding.UTF8.GetString(rawDb));
        Assert.DoesNotContain("login-secret", System.Text.Encoding.UTF8.GetString(rawDb));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(Path.Combine(harness.DirectoryPath, "monta.db"))
            );
    }

    [Fact]
    public async Task AmbiguousRefreshIsNotReplayedNextInvocation()
    {
        using var harness = new CliHarness();
        SetKey(harness);
        var handler = new FakeHttp(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/token")
                ? Response("tokens")
                : throw new TaskCanceledException()
        );
        using var http = new HttpClient(handler);
        var store = new LocalStore(harness.DirectoryPath);
        var auth = Auth(harness, http, store);
        await auth.LoginAsync("id", "secret", default);
        harness.Clock.Now = harness.Clock.Now.AddHours(2);

        await Assert.ThrowsAsync<LoginRequiredException>(async () =>
            await auth.GetAccessTokenAsync()
        );
        var next = Auth(harness, http, store);
        Assert.Equal("login_required", (await next.StatusAsync(default)).State);
        await Assert.ThrowsAsync<LoginRequiredException>(async () =>
            await next.GetAccessTokenAsync()
        );
        Assert.Equal(2, handler.Attempts);
    }

    [Fact]
    public async Task LoginAndStartSavePointerAndLogoutRemovesIt()
    {
        using var harness = new CliHarness();
        SetKey(harness);
        harness.Environment["MONTA_CLIENT_ID"] = "test-id";
        harness.Environment["MONTA_CLIENT_SECRET"] = "test-secret";
        var handler = new FakeHttp(request =>
            request.RequestUri!.AbsolutePath switch
            {
                "/api/v1/auth/token" => Response("tokens"),
                "/api/v1/charges" => Response("control"),
                "/api/v1/charges/4000000002" => Json(
                    Fixture("control").Replace("starting", "charging")
                ),
                _ => throw new InvalidOperationException(),
            }
        );
        using var http = new HttpClient(handler);

        var login = await harness.RunAsync(http, "auth", "login", "--json");
        Assert.Equal(0, login.Code);
        Assert.DoesNotContain("fixture-access", login.Stdout);
        Assert.DoesNotContain("fixture-refresh", login.Stdout);
        Assert.DoesNotContain("test-secret", login.Stdout);

        var start = await harness.RunAsync(
            http,
            "charges",
            "start",
            "--charge-point-id",
            "4000000001",
            "--yes",
            "--json"
        );
        Assert.Equal(0, start.Code);
        Assert.True(start.Json().GetProperty("data").GetProperty("stateConfirmed").GetBoolean());
        Assert.True(
            start.Json().GetProperty("data").GetProperty("recoveryPointerSaved").GetBoolean()
        );
        var status = await harness.RunAsync(http, "auth", "status", "--json");
        Assert.Equal(
            4000000002L,
            status.Json().GetProperty("data").GetProperty("latestChargeId").GetInt64()
        );

        Assert.Equal(0, (await harness.RunAsync(http, "auth", "logout", "--json")).Code);
        var signedOut = await harness.RunAsync(http, "auth", "status", "--json");
        Assert.Equal(
            "signed_out",
            signedOut.Json().GetProperty("data").GetProperty("state").GetString()
        );
        var unauthenticated = await harness.RunAsync(http, "auth", "me", "--json");
        Assert.Equal(3, unauthenticated.Code);
        Assert.Equal(3, handler.Attempts);
    }

    [Fact]
    public async Task PointerWriteFailureDoesNotEraseAcceptedStart()
    {
        using var harness = new CliHarness();
        SetKey(harness);
        var handler = new FakeHttp(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/token"))
                return Response("tokens");

            File.WriteAllText(Path.Combine(harness.DirectoryPath, "monta.db"), "unusable database");
            return Response("control");
        });
        using var http = new HttpClient(handler);
        await Auth(harness, http, new LocalStore(harness.DirectoryPath))
            .LoginAsync("id", "secret", default);

        var start = await harness.RunAsync(
            http,
            "charges",
            "start",
            "--charge-point-id",
            "4000000001",
            "--yes",
            "--json"
        );
        Assert.Equal(0, start.Code);
        var data = start.Json().GetProperty("data");
        Assert.Equal(4000000002L, data.GetProperty("chargeId").GetInt64());
        Assert.False(data.GetProperty("recoveryPointerSaved").GetBoolean());
        Assert.Equal(
            "pointer_not_saved",
            data.GetProperty("warnings")[0].GetProperty("code").GetString()
        );
        Assert.Equal(
            "state_check_failed",
            data.GetProperty("warnings")[1].GetProperty("code").GetString()
        );
        Assert.Equal(2, handler.Attempts);
    }

    private static void SetKey(CliHarness harness) =>
        harness.Environment["MONTA_ENCRYPTION_KEY"] = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32)
        );

    private static LocalAuth Auth(CliHarness harness, HttpClient http, LocalStore store) =>
        new(
            new MontaAuthClient(http),
            store,
            harness.Clock,
            harness.GetEnvironment,
            harness.NativeStore
        );

    private static HttpResponseMessage RotatedTokens() =>
        Json(
            Fixture("tokens")
                .Replace("fixture-access", "new-access")
                .Replace("fixture-refresh", "new-refresh")
                .Replace("01:00:00.123456Z", "02:00:00.654321Z")
        );
}
