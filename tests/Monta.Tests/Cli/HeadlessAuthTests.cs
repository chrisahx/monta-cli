using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Monta.Cli.Auth;
using Monta.Cli.Storage;
using Monta.Core;
using static Monta.Tests.FakeHttp;

namespace Monta.Tests.Cli;

public class HeadlessAuthTests
{
    [Fact]
    public async Task NativeIsPreferredAndLockedExistingVaultNeverFallsBack()
    {
        using var harness = new CliHarness();
        var native = new FakeNativeTokenStore();
        harness.NativeStore = native;
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        var auth = Auth(harness, http);
        var status = await auth.LoginAsync("id", "secret", default);
        Assert.Equal("native", status.KeyProvider);
        Assert.Null(status.Warnings);
        Assert.Equal(1, native.Writes);
        native.Unavailable = true;
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            auth.LoginAsync("id", "secret", default)
        );
        await Assert.ThrowsAsync<LoginRequiredException>(() => auth.StatusAsync(default));
        Assert.False(KeyFile(harness).Exists);
        Assert.Equal(1, native.Writes);
    }

    [Fact]
    public async Task FileFallbackWarnsOnceAndSubsequentInvocationUsesOnlyRecordedProvider()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        harness.Environment["MONTA_CLIENT_ID"] = "id";
        harness.Environment["MONTA_CLIENT_SECRET"] = "secret";
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        var result = await harness.RunAsync(http, "auth", "login", "--json");
        Assert.Equal(0, result.Code);
        var data = result.Json().GetProperty("data");
        Assert.Equal("file", data.GetProperty("keyProvider").GetString());
        Assert.Equal(
            "file_key_storage",
            data.GetProperty("warnings")[0].GetProperty("code").GetString()
        );
        var file = KeyFile(harness);
        var original = File.ReadAllBytes(file.PathName);
        Assert.Equal(32, original.Length);
        Assert.DoesNotContain(Convert.ToBase64String(original), result.Stdout);
        Assert.DoesNotContain("fixture-access", result.Stdout);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(file.PathName)
        );
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(file.PathName)!)
        );
        var vault = new FakeNativeTokenStore();
        harness.NativeStore = vault;
        harness.Environment["MONTA_ENCRYPTION_KEY"] = "ignored-for-recorded-file-provider";
        Assert.Equal("fixture-access", await Auth(harness, http).GetAccessTokenAsync());
        var status = await harness.RunAsync(http, "auth", "status", "--json");
        Assert.Equal(
            "file",
            status.Json().GetProperty("data").GetProperty("keyProvider").GetString()
        );
        var repeated = await Auth(harness, http).LoginAsync("id", "secret", default);
        Assert.Null(repeated.Warnings);
        Assert.Equal(original, File.ReadAllBytes(file.PathName));
        Assert.Equal(0, vault.Reads);
        Assert.Equal(0, (await harness.RunAsync(http, "auth", "logout", "--json")).Code);
        Assert.False(file.Exists);
        Assert.Equal(0, vault.Deletes);
    }

    [Fact]
    public async Task HumanLoginWarnsOnlyForFirstFileBackedLogin()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        harness.Environment["MONTA_CLIENT_ID"] = "id";
        harness.Environment["MONTA_CLIENT_SECRET"] = "secret";
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        var first = await harness.RunAsync(http, "auth", "login");
        Assert.Equal(0, first.Code);
        Assert.Contains("Warning:", first.Stdout);
        Assert.Contains("not an OS vault", first.Stdout);
        var second = await harness.RunAsync(http, "auth", "login");
        Assert.Equal(0, second.Code);
        Assert.DoesNotContain("Warning:", second.Stdout);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("")]
    [InlineData("AQID")]
    public async Task InvalidExternalOverrideFailsBeforeRequestWithoutFallback(string value)
    {
        using var harness = new CliHarness();
        harness.Environment["MONTA_ENCRYPTION_KEY"] = value;
        var handler = new FakeHttp(_ => Response("tokens"));
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        Assert.Equal(0, handler.Attempts);
        Assert.Equal(0, ((FakeNativeTokenStore)harness.NativeStore).Reads);
        Assert.False(KeyFile(harness).Exists);
    }

    [Fact]
    public async Task ExternalKeyPrecedenceWrongKeyProtectionAndDeletion()
    {
        using var harness = new CliHarness();
        var key = RandomNumberGenerator.GetBytes(32);
        harness.Environment["MONTA_ENCRYPTION_KEY"] = Convert.ToBase64String(key);
        var handler = new FakeHttp(_ => Response("tokens"));
        using var http = new HttpClient(handler);
        Assert.Equal(
            "external",
            (await Auth(harness, http).LoginAsync("id", "secret", default)).KeyProvider
        );
        harness.Environment["MONTA_ENCRYPTION_KEY"] = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32)
        );
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        Assert.Equal(1, handler.Attempts);
        harness.Environment.Remove("MONTA_ENCRYPTION_KEY");
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).StatusAsync(default)
        );
        await Auth(harness, http).LogoutAsync(default);
        var native = (FakeNativeTokenStore)harness.NativeStore;
        Assert.Equal(0, native.Reads);
        Assert.Equal(0, native.Deletes);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task MigrationPreservesProviderAndCiphertext(bool external, int expected)
    {
        using var harness = new CliHarness();
        var store = new LocalStore(harness.DirectoryPath);
        await using var stateLock = await store.LockAsync(default);
        var options = new DbContextOptionsBuilder<LocalDatabase>()
            .UseSqlite($"Data Source={store.DatabasePath};Pooling=False")
            .Options;
        await using var db = new LocalDatabase(options);
        await db.GetService<IMigrator>().MigrateAsync("20261210075556_InitialState");
        var key = RandomNumberGenerator.GetBytes(32);
        var tokens = System.Text.Json.JsonSerializer.Deserialize<Monta.Core.Models.MontaTokens>(
            Fixture("tokens"),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        )!;
        var encrypted = TokenCipher.Encrypt(tokens, key);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Credentials (Id, EncryptedTokens, RefreshPending, ExternalKey) VALUES (1, {0}, 0, {1})",
            encrypted,
            external
        );
        await db.Database.MigrateAsync();
        var entry = await db.Credentials.SingleAsync();
        Assert.Equal((KeyProvider)expected, entry.KeyProvider);
        Assert.Equal(encrypted, entry.EncryptedTokens);
        Assert.Equal(
            tokens.AccessToken,
            TokenCipher.Decrypt(entry.EncryptedTokens, key).AccessToken
        );
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("short")]
    [InlineData("wrong")]
    public async Task ExistingFileFailuresNeverRequestTokensOrReplaceKey(string failure)
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var handler = new FakeHttp(_ => Response("tokens"));
        using var http = new HttpClient(handler);
        await Auth(harness, http).LoginAsync("id", "secret", default);
        var file = KeyFile(harness);
        if (failure == "missing")
            File.Delete(file.PathName);
        else
            File.WriteAllBytes(
                file.PathName,
                RandomNumberGenerator.GetBytes(failure == "short" ? 3 : 32)
            );
        var before = File.Exists(file.PathName) ? File.ReadAllBytes(file.PathName) : null;
        var native = new FakeNativeTokenStore();
        harness.NativeStore = native;
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        await Assert.ThrowsAsync<LoginRequiredException>(async () =>
            await Auth(harness, http).GetAccessTokenAsync()
        );
        Assert.Equal(1, handler.Attempts);
        Assert.Equal(0, native.Reads);
        Assert.Equal(before, File.Exists(file.PathName) ? File.ReadAllBytes(file.PathName) : null);
    }

    [Fact]
    public async Task InterruptedLoginReusesOrphanAndRejectsPartialOrphan()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var file = KeyFile(harness);
        byte[] key;
        await using (var stateLock = await new LocalStore(harness.DirectoryPath).LockAsync(default))
            key = file.Create();
        harness.NativeStore = new FakeNativeTokenStore();
        var handler = new FakeHttp(_ => Response("tokens"));
        using var http = new HttpClient(handler);
        Assert.Equal(
            "file",
            (await Auth(harness, http).LoginAsync("id", "secret", default)).KeyProvider
        );
        Assert.Equal(key, File.ReadAllBytes(file.PathName));
        await Auth(harness, http).LogoutAsync(default);
        file.Create();
        File.WriteAllBytes(file.PathName, [1, 2]);
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(file.PathName));
        Assert.Equal(1, handler.Attempts);
    }

    [Fact]
    public async Task ConcurrentLoginsAndSeparateStoresDoNotOverwriteOrShareFileKeys()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var first = new CliHarness();
        using var second = new CliHarness();
        second.Environment["XDG_CONFIG_HOME"] = first.GetEnvironment("XDG_CONFIG_HOME")!;
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        await Task.WhenAll(
            Auth(first, http).LoginAsync("id", "secret", default),
            Auth(first, http).LoginAsync("id", "secret", default)
        );
        var one = KeyFile(first);
        var key = File.ReadAllBytes(one.PathName);
        await Auth(second, http).LoginAsync("id", "secret", default);
        var two = KeyFile(second);
        Assert.NotEqual(one.PathName, two.PathName);
        Assert.False(key.SequenceEqual(File.ReadAllBytes(two.PathName)));
        await Auth(first, http).LogoutAsync(default);
        Assert.True(two.Exists);
        Assert.Equal("fixture-access", await Auth(second, http).GetAccessTokenAsync());
    }

    [Theory]
    [InlineData("link-file")]
    [InlineData("link-directory")]
    [InlineData("public-directory")]
    [InlineData("public-file")]
    [InlineData("directory-file")]
    public async Task UnsafePathsAreRejectedWithoutKeyReplacement(string scenario)
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var file = KeyFile(harness);
        var key = file.Create();
        var directory = Path.GetDirectoryName(file.PathName)!;
        var target = Path.Combine(harness.DirectoryPath, "original");
        switch (scenario)
        {
            case "link-file":
                File.Move(file.PathName, target);
                File.CreateSymbolicLink(file.PathName, target);
                break;
            case "link-directory":
                Directory.Move(directory, target);
                Directory.CreateSymbolicLink(directory, target);
                break;
            case "public-directory":
                File.SetUnixFileMode(directory, (UnixFileMode)511);
                break;
            case "public-file":
                File.SetUnixFileMode(file.PathName, (UnixFileMode)420);
                break;
            case "directory-file":
                File.Delete(file.PathName);
                Directory.CreateDirectory(file.PathName);
                break;
        }
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        if (scenario == "link-file")
            Assert.Equal(key, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task LogoutRemovesCredentialsAndPointerBeforeFailedCleanupAndCanRetry()
    {
        using var harness = new CliHarness();
        var native = new FakeNativeTokenStore();
        harness.NativeStore = native;
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        var auth = Auth(harness, http);
        await auth.LoginAsync("id", "secret", default);
        await new LocalStore(harness.DirectoryPath).RememberChargeAsync(1, 2, default);
        native.Unavailable = true;
        var error = await Assert.ThrowsAsync<LoginRequiredException>(() =>
            auth.LogoutAsync(default)
        );
        Assert.Contains("credentials and recovery pointer were removed", error.Message);
        var store = new LocalStore(harness.DirectoryPath);
        await using (var stateLock = await store.LockAsync(default))
        await using (var db = await store.OpenAsync(default))
        {
            Assert.Empty(await db.Credentials.ToListAsync());
            Assert.Empty(await db.LatestCharges.ToListAsync());
            Assert.Single(await db.KeyCleanups.ToListAsync());
        }
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            auth.LoginAsync("id", "secret", default)
        );
        native.Unavailable = false;
        await auth.LogoutAsync(default);
        Assert.Null(native.Key);
        Assert.Equal(2, native.Deletes);
    }

    [Fact]
    public async Task FileCleanupFailureCanBeRetried()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        var auth = Auth(harness, http);
        await auth.LoginAsync("id", "secret", default);
        var file = KeyFile(harness);
        File.SetUnixFileMode(file.PathName, (UnixFileMode)420);
        await Assert.ThrowsAsync<LoginRequiredException>(() => auth.LogoutAsync(default));
        Assert.Equal("signed_out", (await auth.StatusAsync(default)).State);
        File.SetUnixFileMode(file.PathName, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await auth.LogoutAsync(default);
        Assert.False(file.Exists);
    }

    [Fact]
    public async Task UnpersistedNativeKeyFallsBackAndStatelessNeverTouchesKeys()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var native = new FakeNativeTokenStore { DropWrites = true };
        harness.NativeStore = native;
        using var http = new HttpClient(new FakeHttp(_ => Response("tokens")));
        harness.Environment["MONTA_ACCESS_TOKEN"] = "stateless-fixture";
        Assert.Equal("stateless-fixture", await Auth(harness, http).GetAccessTokenAsync());
        Assert.False(Directory.Exists(harness.DirectoryPath));
        Assert.Equal(0, native.Reads);
        harness.Environment.Remove("MONTA_ACCESS_TOKEN");
        Assert.Equal(
            "file",
            (await Auth(harness, http).LoginAsync("id", "secret", default)).KeyProvider
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(32)]
    public async Task MissingCorruptOrWrongNativeKeyNeverCreatesReplacement(int length)
    {
        using var harness = new CliHarness();
        var native = new FakeNativeTokenStore();
        harness.NativeStore = native;
        var handler = new FakeHttp(_ => Response("tokens"));
        using var http = new HttpClient(handler);
        await Auth(harness, http).LoginAsync("id", "secret", default);
        native.Key = length == 0 ? null : RandomNumberGenerator.GetBytes(length);
        var before = native.Key?.ToArray();
        await Assert.ThrowsAsync<LoginRequiredException>(() =>
            Auth(harness, http).LoginAsync("id", "secret", default)
        );
        Assert.Equal(before, native.Key);
        Assert.Equal(1, native.Writes);
        Assert.Equal(1, handler.Attempts);
        Assert.False(KeyFile(harness).Exists);
    }

    [Fact]
    public async Task FailedFirstRequestLeavesFullyWrittenKeyForNextLogin()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var file = KeyFile(harness);
        byte[]? original = null;
        using var failing = new HttpClient(
            new FakeHttp(_ =>
            {
                original = file.Load();
                throw new IOException("Simulated interrupted request.");
            })
        );
        await Assert.ThrowsAsync<MontaApiException>(() =>
            Auth(harness, failing).LoginAsync("id", "secret", default)
        );
        Assert.NotNull(original);
        Assert.Equal(original, file.Load());
        var native = new FakeNativeTokenStore();
        harness.NativeStore = native;
        using var succeeding = new HttpClient(new FakeHttp(_ => Response("tokens")));
        Assert.Equal(
            "file",
            (await Auth(harness, succeeding).LoginAsync("id", "secret", default)).KeyProvider
        );
        Assert.Equal(original, file.Load());
        Assert.Equal(0, native.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FifoAndHardLinkedKeysAreRejected(bool fifo)
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        var file = KeyFile(harness);
        file.Create();
        if (fifo)
        {
            File.Delete(file.PathName);
            Assert.Equal(0, MakeFifo(file.PathName, 0x180));
        }
        else
            Assert.Equal(0, Link(file.PathName, Path.Combine(harness.DirectoryPath, "hardlink")));
        Assert.Throws<UnauthorizedAccessException>(() => file.Load());
    }

    [Fact]
    public void StoreIdentityIsCanonicalAndOnlyAbsoluteXdgPathsAreUsed()
    {
        if (!OperatingSystem.IsLinux())
            return;
        using var harness = new CliHarness();
        Directory.CreateDirectory(harness.DirectoryPath);
        var real = Path.Combine(harness.DirectoryPath, "real");
        Directory.CreateDirectory(real);
        var alias = Path.Combine(harness.DirectoryPath, "alias");
        Directory.CreateSymbolicLink(alias, real);
        var first = new FileTokenKey(harness.GetEnvironment, Path.Combine(real, "monta.db"));
        var second = new FileTokenKey(harness.GetEnvironment, Path.Combine(alias, "monta.db"));
        Assert.Equal(first.PathName, second.PathName);
        Assert.StartsWith(harness.GetEnvironment("XDG_CONFIG_HOME")!, first.PathName);
        var relative = new FileTokenKey(_ => "relative-config", Path.Combine(real, "monta.db"));
        Assert.StartsWith(
            Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
                ".config"
            ),
            relative.PathName
        );
    }

    [DllImport("libc", EntryPoint = "mkfifo")]
    private static extern int MakeFifo(string path, uint mode);

    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link(string existing, string path);

    private static FileTokenKey KeyFile(CliHarness harness) =>
        new(harness.GetEnvironment, Path.Combine(harness.DirectoryPath, "monta.db"));

    private static LocalAuth Auth(CliHarness harness, HttpClient http) =>
        new(
            new MontaAuthClient(http),
            new LocalStore(harness.DirectoryPath),
            harness.Clock,
            harness.GetEnvironment,
            harness.NativeStore
        );
}
