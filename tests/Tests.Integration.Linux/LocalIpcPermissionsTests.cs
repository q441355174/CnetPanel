using CnetPanel.Shared.Transport;

namespace Tests.Integration.Linux;

public sealed class LocalIpcPermissionsTests
{
    [Fact]
    public void UnixSocketDirectoryAndFile_UseRestrictedModes()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), $"netpanel-ipc-{Guid.NewGuid():N}");
        var socketPath = Path.Combine(root, "daemon.sock");
        try
        {
            LocalIpcPermissions.PrepareUnixSocketDirectory(socketPath);
            File.WriteAllText(socketPath, string.Empty);
            LocalIpcPermissions.RestrictUnixSocket(socketPath);

            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute,
                File.GetUnixFileMode(root));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite,
                File.GetUnixFileMode(socketPath));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
