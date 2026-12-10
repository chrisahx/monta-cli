using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Monta.Cli.Storage;

namespace Monta.Cli.Auth;

internal sealed class FileTokenKey
{
    private const UnixFileMode FileModeBits = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    internal string PathName { get; }
    private readonly string _directory;

    internal FileTokenKey(Func<string, string?> environment, string databasePath)
    {
        var root = ConfigurationRoot(environment);
        if (!Path.IsPathFullyQualified(root))
            throw new IOException("Could not locate a private user configuration directory.");
        _directory = Path.Combine(root, "monta-cli", "keys");
        var canonical = CanonicalPath(databasePath);
        var id = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
        PathName = Path.Combine(_directory, id + ".key");
    }

    internal bool Exists
    {
        get
        {
            try
            {
                _ = File.GetAttributes(PathName);
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new FileInfo(PathName).LinkTarget is not null;
            }
        }
    }

    internal byte[] Create()
    {
        PrepareDirectories(create: true);
        if (Exists)
            return Load();
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var stream = CreateExclusive();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(stream.SafeFileHandle, FileModeBits);
            stream.Write(key);
            stream.Flush(flushToDisk: true);
            return key;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw new LoginRequiredException(
                "Could not create a private token key. Check configuration directory permissions. An interrupted or invalid orphan key requires explicit cleanup before login."
            );
        }
    }

    private FileStream CreateExclusive() =>
        OperatingSystem.IsWindows()
            ? PrivateFiles.OpenWindowsFile(PathName, FileShare.None, FileMode.CreateNew)
            : new FileStream(
                PathName,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = FileModeBits,
                }
            );

    internal byte[] Load()
    {
        PrepareDirectories(create: false);
        ValidatePath(PathName, directory: false);
        using var stream = OpenExisting();
        if (!stream.CanSeek || stream.Length != 32)
            throw new IOException("Invalid token key file.");
        var key = new byte[32];
        try
        {
            stream.ReadExactly(key);
            return key;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    internal void Delete()
    {
        if (!Exists)
            return;
        PrepareDirectories(create: false);
        ValidatePath(PathName, directory: false);
        File.Delete(PathName);
    }

    private FileStream OpenExisting()
    {
        if (OperatingSystem.IsWindows())
            return new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.None);
        // Nonblocking prevents a malicious FIFO from hanging login; no-follow rejects link swaps.
        var flags = OperatingSystem.IsMacOS() ? 0x4 | 0x100 | 0x1000000 : 0x800 | 0x20000 | 0x80000;
        var fd = OpenUnix(PathName, flags);
        if (fd < 0)
            throw new IOException("Could not open token key file.");
        var handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
        try
        {
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenUnix(string path, int flags);

    private void PrepareDirectories(bool create)
    {
        var app = Directory.GetParent(_directory)!.FullName;
        RejectAncestorLinks(app);
        foreach (var path in new[] { app, _directory })
        {
            if (!Directory.Exists(path) && create)
                PrivateFiles.PrepareDirectory(path);
            ValidatePath(path, directory: true);
        }
    }

    private static void RejectAncestorLinks(string path)
    {
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
            PrivateFiles.RejectLink(current.FullName);
    }

    private static void ValidatePath(string path, bool directory)
    {
        PrivateFiles.RejectLink(path);
        var attributes = File.GetAttributes(path);
        if (
            attributes.HasFlag(FileAttributes.Directory) != directory
            || attributes.HasFlag(FileAttributes.Device)
        )
            throw new IOException("Unsafe token key path.");
        if (OperatingSystem.IsWindows())
            ValidateWindows(path, directory);
        else
            UnixKeySecurity.Validate(path, directory);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ValidateWindows(string path, bool directory)
    {
        using var identity = WindowsIdentity.GetCurrent();
        FileSystemSecurity acl = directory
            ? new DirectoryInfo(path).GetAccessControl()
            : new FileInfo(path).GetAccessControl();
        if (
            !acl.AreAccessRulesProtected
            || !Equals(acl.GetOwner(typeof(SecurityIdentifier)), identity.User)
        )
            throw new UnauthorizedAccessException("Unsafe token key owner or ACL.");
        ValidateWindowsRules(acl, identity.User);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ValidateWindowsRules(FileSystemSecurity acl, SecurityIdentifier? user)
    {
        foreach (
            FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier))
        )
            if (
                rule.AccessControlType == AccessControlType.Allow
                && !Equals(rule.IdentityReference, user)
            )
                throw new UnauthorizedAccessException("Token key ACL permits another user.");
    }

    private static string ConfigurationRoot(Func<string, string?> environment)
    {
        if (OperatingSystem.IsLinux())
        {
            var xdg = environment("XDG_CONFIG_HOME");
            return xdg is not null && Path.IsPathFullyQualified(xdg)
                ? xdg
                : Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
                    ".config"
                );
        }
        return System.Environment.GetFolderPath(
            System.Environment.SpecialFolder.ApplicationData,
            System.Environment.SpecialFolderOption.DoNotVerify
        );
    }

    private static string CanonicalPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (
            var part in full[current.Length..]
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
        )
        {
            current = Path.Combine(current, part);
            if (new FileInfo(current).LinkTarget is not null)
                current = new FileInfo(current).ResolveLinkTarget(true)!.FullName;
        }
        return OperatingSystem.IsWindows() ? current.ToUpperInvariant() : current;
    }
}
