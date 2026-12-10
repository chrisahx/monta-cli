using Monta.Cli.Auth;

namespace Monta.Tests.Cli;

internal sealed class FakeNativeTokenStore : INativeTokenStore
{
    internal byte[]? Key { get; set; }
    internal bool Unavailable { get; set; }
    internal bool DropWrites { get; set; }
    internal int Reads { get; private set; }
    internal int Writes { get; private set; }
    internal int Deletes { get; private set; }

    public byte[]? Read()
    {
        Reads++;
        Check();
        return Key?.ToArray();
    }

    public void Write(byte[] key)
    {
        Writes++;
        Check();
        if (!DropWrites)
            Key = key.ToArray();
    }

    public void Delete()
    {
        Deletes++;
        Check();
        Key = null;
    }

    private void Check()
    {
        if (Unavailable)
            throw new IOException("Fake vault is locked.");
    }
}
