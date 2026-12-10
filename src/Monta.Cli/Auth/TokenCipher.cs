using System.Security.Cryptography;
using System.Text.Json;
using Monta.Core.Models;

namespace Monta.Cli.Auth;

internal static class TokenCipher
{
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int PrefixLength = NonceLength + TagLength;
    private static ReadOnlySpan<byte> Purpose => "Monta.Cli tokens v1"u8;

    internal static byte[] Encrypt(MontaTokens tokens, byte[] key)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(tokens);
        try
        {
            var result = new byte[PrefixLength + bytes.Length];
            RandomNumberGenerator.Fill(result.AsSpan(0, NonceLength));
            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(
                result.AsSpan(0, NonceLength),
                bytes,
                result.AsSpan(PrefixLength),
                result.AsSpan(NonceLength, TagLength),
                Purpose
            );
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    internal static MontaTokens Decrypt(ReadOnlySpan<byte> encrypted, byte[] key)
    {
        if (encrypted.Length <= PrefixLength)
            throw new CryptographicException();
        var bytes = new byte[encrypted.Length - PrefixLength];
        try
        {
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(
                encrypted[..NonceLength],
                encrypted[PrefixLength..],
                encrypted[NonceLength..PrefixLength],
                bytes,
                Purpose
            );
            return JsonSerializer.Deserialize<MontaTokens>(bytes)
                ?? throw new CryptographicException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
