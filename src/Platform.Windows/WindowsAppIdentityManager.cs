using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using CnetPanel.Shared.Platform;
using Microsoft.Win32.SafeHandles;

namespace CnetPanel.Platform.Windows;

public interface IWindowsAppIdentityManager
{
    Task EnsureCreatedAsync(string userName, CancellationToken cancellationToken);
    Task GrantLaunchAccessAsync(string userName, string executablePath, string workingDirectory, CancellationToken cancellationToken);
}

public sealed class WindowsAppIdentityManager : IWindowsAppIdentityManager
{
    public Task EnsureCreatedAsync(string userName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows app identity management requires Windows.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        ValidateUserName(userName);
        EnsureLocalUser(userName);
        var sid = ResolveSid(userName);
        RejectAdministrator(userName);
        DenyInteractiveLogon(sid);
        return Task.CompletedTask;
    }

    public Task GrantLaunchAccessAsync(string userName, string executablePath, string workingDirectory, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows app identity management requires Windows.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        ValidateUserName(userName);
        var sid = ResolveSid(userName);
        GrantDirectoryReadAndExecute(workingDirectory, sid);
        GrantFileReadAndExecute(executablePath, sid);
        return Task.CompletedTask;
    }

    private static void EnsureLocalUser(string userName)
    {
        var status = NativeMethods.NetUserGetInfo(null, userName, 0, out var existingUser);
        if (status == NativeMethods.Success)
        {
            NativeMethods.NetApiBufferFree(existingUser);
            return;
        }

        if (status != NativeMethods.UserNotFound)
        {
            throw new Win32Exception(checked((int)status), "Querying the Windows app account failed.");
        }

        var user = new NativeMethods.UserInfo1
        {
            Name = userName,
            Password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + "aA1!",
            Privilege = NativeMethods.UserPrivilegeUser,
            Comment = "NetPanel managed application account",
            Flags = NativeMethods.UserScript | NativeMethods.UserDontExpirePassword | NativeMethods.UserPasswordCantChange,
        };
        status = NativeMethods.NetUserAdd(null, 1, ref user, out _);
        if (status is not (NativeMethods.Success or NativeMethods.UserExists))
        {
            throw new Win32Exception(checked((int)status), "Creating the Windows app account failed.");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RejectAdministrator(string userName)
    {
        var administratorGroup = ((NTAccount)new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)
            .Translate(typeof(NTAccount))).Value.Split('\\')[^1];
        var status = NativeMethods.NetUserGetLocalGroups(
            null,
            userName,
            0,
            NativeMethods.IncludeIndirectGroups,
            out var buffer,
            NativeMethods.MaximumPreferredLength,
            out var entriesRead,
            out _);
        if (status != NativeMethods.Success)
        {
            throw new Win32Exception(checked((int)status), "Checking Windows app account groups failed.");
        }

        try
        {
            var entrySize = Marshal.SizeOf<NativeMethods.LocalGroupUsersInfo0>();
            for (var index = 0; index < entriesRead; index++)
            {
                var entry = Marshal.PtrToStructure<NativeMethods.LocalGroupUsersInfo0>(IntPtr.Add(buffer, checked((int)index * entrySize)));
                if (string.Equals(entry.Name, administratorGroup, StringComparison.OrdinalIgnoreCase))
                {
                    throw new SecurityException("Administrator accounts cannot run managed applications.");
                }
            }
        }
        finally
        {
            NativeMethods.NetApiBufferFree(buffer);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void DenyInteractiveLogon(SecurityIdentifier sid)
    {
        var attributes = new NativeMethods.LsaObjectAttributes { Length = Marshal.SizeOf<NativeMethods.LsaObjectAttributes>() };
        var status = NativeMethods.LsaOpenPolicy(
            IntPtr.Zero,
            ref attributes,
            NativeMethods.PolicyLookupNames | NativeMethods.PolicyCreateAccount,
            out var policy);
        ThrowLsaError(status, "Opening the Windows local security policy");
        using (policy)
        {
            var sidBytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(sidBytes, 0);
            var sidHandle = GCHandle.Alloc(sidBytes, GCHandleType.Pinned);
            var rights = new[]
            {
                new LsaUnicodeStringBuffer("SeDenyInteractiveLogonRight"),
                new LsaUnicodeStringBuffer("SeDenyRemoteInteractiveLogonRight"),
            };
            try
            {
                status = NativeMethods.LsaAddAccountRights(
                    policy,
                    sidHandle.AddrOfPinnedObject(),
                    rights.Select(right => right.Value).ToArray(),
                    checked((uint)rights.Length));
                ThrowLsaError(status, "Restricting Windows app account logon rights");
            }
            finally
            {
                foreach (var right in rights)
                {
                    right.Dispose();
                }

                sidHandle.Free();
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void GrantDirectoryReadAndExecute(string path, SecurityIdentifier sid)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (!directory.Exists)
        {
            throw new DirectoryNotFoundException("The application working directory was not found.");
        }

        var security = directory.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(
            sid,
            FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        AddNoWriteRule(security, sid, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        directory.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void GrantFileReadAndExecute(string path, SecurityIdentifier sid)
    {
        var file = new FileInfo(Path.GetFullPath(path));
        if (!file.Exists)
        {
            throw new FileNotFoundException("The application executable was not found.", file.FullName);
        }

        var security = file.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        AddNoWriteRule(security, sid, InheritanceFlags.None);
        file.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void AddNoWriteRule(FileSystemSecurity security, SecurityIdentifier sid, InheritanceFlags inheritanceFlags)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            sid,
            FileSystemRights.WriteData |
            FileSystemRights.AppendData |
            FileSystemRights.WriteAttributes |
            FileSystemRights.WriteExtendedAttributes |
            FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions |
            FileSystemRights.TakeOwnership,
            inheritanceFlags,
            PropagationFlags.None,
            AccessControlType.Deny));
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier ResolveSid(string userName) =>
        (SecurityIdentifier)new NTAccount(Environment.MachineName, userName).Translate(typeof(SecurityIdentifier));

    private static void ValidateUserName(string userName)
    {
        if (!WindowsRunAsIdentity.IsValidAppUser(userName))
        {
            throw new ArgumentException("Windows app identity is invalid.", nameof(userName));
        }
    }

    private static void ThrowLsaError(uint status, string operation)
    {
        if (status != 0)
        {
            throw new Win32Exception(checked((int)NativeMethods.LsaNtStatusToWinError(status)), $"{operation} failed.");
        }
    }

    private sealed class LsaUnicodeStringBuffer : IDisposable
    {
        public LsaUnicodeStringBuffer(string value)
        {
            Pointer = Marshal.StringToHGlobalUni(value);
            Value = new NativeMethods.LsaUnicodeString
            {
                Length = checked((ushort)(value.Length * sizeof(char))),
                MaximumLength = checked((ushort)((value.Length + 1) * sizeof(char))),
                Buffer = Pointer,
            };
        }

        private IntPtr Pointer { get; }
        public NativeMethods.LsaUnicodeString Value { get; }
        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }

    private sealed class SafeLsaPolicyHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private SafeLsaPolicyHandle() : base(ownsHandle: true) { }
        protected override bool ReleaseHandle() => NativeMethods.LsaClose(handle) == 0;
    }

    private static class NativeMethods
    {
        internal const uint Success = 0;
        internal const uint UserNotFound = 2221;
        internal const uint UserExists = 2224;
        internal const uint UserPrivilegeUser = 1;
        internal const uint UserScript = 0x0001;
        internal const uint UserPasswordCantChange = 0x0040;
        internal const uint UserDontExpirePassword = 0x10000;
        internal const uint IncludeIndirectGroups = 0x0001;
        internal const uint MaximumPreferredLength = uint.MaxValue;
        internal const uint PolicyCreateAccount = 0x00000010;
        internal const uint PolicyLookupNames = 0x00000800;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct UserInfo1
        {
            [MarshalAs(UnmanagedType.LPWStr)] internal string Name;
            [MarshalAs(UnmanagedType.LPWStr)] internal string Password;
            internal uint PasswordAge;
            internal uint Privilege;
            [MarshalAs(UnmanagedType.LPWStr)] internal string? HomeDirectory;
            [MarshalAs(UnmanagedType.LPWStr)] internal string Comment;
            internal uint Flags;
            [MarshalAs(UnmanagedType.LPWStr)] internal string? ScriptPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct LocalGroupUsersInfo0
        {
            [MarshalAs(UnmanagedType.LPWStr)] internal string Name;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct LsaObjectAttributes
        {
            internal int Length;
            internal IntPtr RootDirectory;
            internal IntPtr ObjectName;
            internal uint Attributes;
            internal IntPtr SecurityDescriptor;
            internal IntPtr SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct LsaUnicodeString
        {
            internal ushort Length;
            internal ushort MaximumLength;
            internal IntPtr Buffer;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint NetUserGetInfo(string? serverName, string userName, uint level, out IntPtr buffer);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint NetUserAdd(string? serverName, uint level, ref UserInfo1 userInfo, out uint parameterError);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint NetUserGetLocalGroups(
            string? serverName,
            string userName,
            uint level,
            uint flags,
            out IntPtr buffer,
            uint preferredMaximumLength,
            out uint entriesRead,
            out uint totalEntries);

        [DllImport("netapi32.dll")]
        internal static extern uint NetApiBufferFree(IntPtr buffer);

        [DllImport("advapi32.dll")]
        internal static extern uint LsaOpenPolicy(IntPtr systemName, ref LsaObjectAttributes objectAttributes, uint desiredAccess, out SafeLsaPolicyHandle policyHandle);

        [DllImport("advapi32.dll")]
        internal static extern uint LsaAddAccountRights(SafeLsaPolicyHandle policyHandle, IntPtr accountSid, [In] LsaUnicodeString[] userRights, uint countOfRights);

        [DllImport("advapi32.dll")]
        internal static extern uint LsaClose(IntPtr policyHandle);

        [DllImport("advapi32.dll")]
        internal static extern uint LsaNtStatusToWinError(uint status);
    }
}
