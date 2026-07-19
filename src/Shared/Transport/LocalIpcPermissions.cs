namespace CnetPanel.Shared.Transport;

public static class LocalIpcPermissions
{
    private const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
    private const UnixFileMode SocketMode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite;

    public static void PrepareUnixSocketDirectory(string socketPath)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix socket permissions require a Unix platform.");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(socketPath))
            ?? throw new ArgumentException("Unix socket path must include a directory.", nameof(socketPath));
        Directory.CreateDirectory(directory);
        File.SetUnixFileMode(directory, DirectoryMode);
    }

    public static void RestrictUnixSocket(string socketPath)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Unix socket permissions require a Unix platform.");
        }

        File.SetUnixFileMode(Path.GetFullPath(socketPath), SocketMode);
    }
}
