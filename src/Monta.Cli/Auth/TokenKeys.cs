using System.Security.Cryptography;
using Latchkey;
using Monta.Cli.Storage;

namespace Monta.Cli.Auth;

internal interface INativeTokenStore
{
    byte[]? Read();
    void Write(byte[] key);
    void Delete();
}

internal sealed class NativeTokenStore : INativeTokenStore
{
    private const string KeyName = "token-encryption-v1";

    private static ILatchkey Store() => LatchkeyFactory.Create("com.github.chrisahx.monta-cli");

    public byte[]? Read() => Store().GetBytes(KeyName);

    public void Write(byte[] key) => Store().Set(KeyName, key);

    public void Delete() => Store().Delete(KeyName);
}

// All operations are called under the associated database state lock.
internal sealed class TokenKeys(
    Func<string, string?> environment,
    string databasePath,
    INativeTokenStore? nativeStore = null
)
{
    private readonly INativeTokenStore _native = nativeStore ?? new NativeTokenStore();
    private readonly FileTokenKey _file = new(environment, databasePath);

    internal (KeyProvider Provider, byte[] Key) Select()
    {
        if (environment("MONTA_ENCRYPTION_KEY") is not null)
            return (KeyProvider.External, Load(KeyProvider.External));
        // An interrupted first login may already have persisted a file key.
        if (_file.Exists)
            return (KeyProvider.File, Load(KeyProvider.File));
        try
        {
            return (KeyProvider.Native, CreateNative());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (KeyProvider.File, _file.Create());
        }
    }

    internal byte[] Load(KeyProvider provider)
    {
        try
        {
            return Validate(
                provider switch
                {
                    KeyProvider.External => ExternalKey(),
                    KeyProvider.Native => _native.Read(),
                    KeyProvider.File => _file.Load(),
                    _ => null,
                }
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LoginRequiredException(
                $"The saved {provider} token key is unavailable or invalid. Restore the original key, unlock the OS vault, or run monta auth logout then login. Invalid orphan file keys require explicit removal from the configuration keys directory; do not replace keys for a saved login."
            );
        }
    }

    internal void Delete(KeyProvider provider)
    {
        try
        {
            if (provider == KeyProvider.Native)
                _native.Delete();
            else if (provider == KeyProvider.File)
                _file.Delete();
            else if (provider != KeyProvider.External)
                throw new IOException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LoginRequiredException(
                "Local credentials and recovery pointer were removed, but key cleanup is incomplete. Unlock the OS vault or check the configuration key directory permissions, then retry monta auth logout."
            );
        }
    }

    private byte[]? ExternalKey() =>
        environment("MONTA_ENCRYPTION_KEY") is { } value ? Convert.FromBase64String(value) : null;

    private byte[] CreateNative()
    {
        var existing = _native.Read();
        if (existing is not null)
            return Validate(existing);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            _native.Write(key);
            var persisted = Validate(_native.Read());
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(key, persisted))
                    throw new CryptographicException();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(persisted);
            }
            return key;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    private static byte[] Validate(byte[]? key)
    {
        if (key?.Length == 32)
            return key;
        if (key is not null)
            CryptographicOperations.ZeroMemory(key);
        throw new CryptographicException();
    }
}
