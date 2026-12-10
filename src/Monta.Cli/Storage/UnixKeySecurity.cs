using System.Runtime.InteropServices;

namespace Monta.Cli.Storage;

// statx has the same layout on Linux architectures. Darwin uses its native stat layout.
internal static class UnixKeySecurity
{
    internal static void Validate(string path, bool directory)
    {
        var identity = ReadIdentity(path);
        if (identity.Owner != GetEffectiveUser() || identity.Mode != ExpectedMode(directory))
            throw new UnauthorizedAccessException(
                "Token key paths require current-user ownership, private permissions and regular file types."
            );
        if (!directory && identity.Links != 1)
            throw new UnauthorizedAccessException("Token key files must not have hard links.");
    }

    private static int ExpectedMode(bool directory) => directory ? 0x4000 | 0x1c0 : 0x8000 | 0x180;

    private readonly record struct Identity(uint Owner, ushort Mode, uint Links);

    private static Identity ReadIdentity(string path)
    {
        if (OperatingSystem.IsLinux())
            return ReadLinux(path);
        if (OperatingSystem.IsMacOS())
            return ReadDarwin(path);
        throw new PlatformNotSupportedException(
            "Private file keys require Linux, macOS or Windows."
        );
    }

    private static Identity ReadLinux(string path)
    {
        if (Statx(-100, path, 0x100, 0x7ff, out var stat) != 0)
            throw new IOException("Could not inspect token key path.");
        return new(stat.Owner, stat.Mode, stat.Links);
    }

    private static Identity ReadDarwin(string path)
    {
        DarwinStat stat;
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? Lstat64(path, out stat)
                : Lstat(path, out stat);
        if (result != 0)
            throw new IOException("Could not inspect token key path.");
        return new(stat.Owner, stat.Mode, stat.Links);
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStat
    {
        [FieldOffset(16)]
        public uint Links;

        [FieldOffset(20)]
        public uint Owner;

        [FieldOffset(28)]
        public ushort Mode;
    }

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(4)]
        public ushort Mode;

        [FieldOffset(6)]
        public ushort Links;

        [FieldOffset(16)]
        public uint Owner;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int Statx(
        int directory,
        string path,
        int flags,
        uint mask,
        out LinuxStat stat
    );

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int Lstat(string path, out DarwinStat stat);

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    private static extern int Lstat64(string path, out DarwinStat stat);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUser();
}
