using System.Runtime.Versioning;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CnetPanel.Platform.Windows;

public static class WindowsSecretPermissions
{
    [SupportedOSPlatform("windows")]
    public static void RestrictDirectory(string path)
    {
        var directory = EnsureDirectory(path);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in AllowedSids())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        directory.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    public static void RestrictFile(string path)
    {
        var file = EnsureFile(path);
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in AllowedSids())
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        file.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static DirectoryInfo EnsureDirectory(string path)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (!directory.Exists)
        {
            throw new DirectoryNotFoundException($"Secret directory was not found: {directory.FullName}");
        }

        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new SecurityException("Secret directory cannot be a reparse point.");
        }

        return directory;
    }

    [SupportedOSPlatform("windows")]
    private static FileInfo EnsureFile(string path)
    {
        var file = new FileInfo(Path.GetFullPath(path));
        if (!file.Exists)
        {
            throw new FileNotFoundException("Secret file was not found.", file.FullName);
        }

        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new SecurityException("Secret file cannot be a reparse point.");
        }

        return file;
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<SecurityIdentifier> AllowedSids()
    {
        yield return WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The daemon process does not have a Windows user SID.");
        yield return new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        yield return new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
    }
}
