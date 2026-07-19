using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace CnetPanel.Worker.Windows;

internal static class WindowsS4ULogon
{
    [SupportedOSPlatform("windows")]
    public static SafeAccessTokenHandle AcquirePrimaryToken(string userName)
    {
        var processName = CreateLsaString("NetPanel");
        var packageName = CreateLsaString("MICROSOFT_AUTHENTICATION_PACKAGE_V1_0");
        var originName = CreateLsaString("NetPanel");
        try
        {
            ThrowLsaError(NativeMethods.LsaRegisterLogonProcess(ref processName.Value, out var lsaHandle, out _), 0, "Registering the S4U logon process");
            using (lsaHandle)
            {
                ThrowLsaError(NativeMethods.LsaLookupAuthenticationPackage(lsaHandle, ref packageName.Value, out var authenticationPackage), 0, "Looking up the S4U authentication package");
                using var authentication = CreateAuthenticationBuffer(userName, Environment.MachineName);
                var source = new NativeMethods.TokenSource { SourceName = "NETPANEL"u8.ToArray() };
                if (!NativeMethods.AllocateLocallyUniqueId(out source.SourceIdentifier))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Creating the S4U token source failed.");
                }

                var status = NativeMethods.LsaLogonUser(
                    lsaHandle,
                    ref originName.Value,
                    NativeMethods.SecurityLogonType.Network,
                    authenticationPackage,
                    authentication.Pointer,
                    checked((uint)authentication.Length),
                    IntPtr.Zero,
                    ref source,
                    out var profileBuffer,
                    out _,
                    out _,
                    out var impersonationToken,
                    out _,
                    out var subStatus);
                if (profileBuffer != IntPtr.Zero)
                {
                    NativeMethods.LsaFreeReturnBuffer(profileBuffer);
                }

                ThrowLsaError(status, subStatus, "S4U logon");
                using (impersonationToken)
                {
                    ValidateTokenIdentity(impersonationToken, userName);
                    if (!NativeMethods.DuplicateTokenEx(
                        impersonationToken,
                        NativeMethods.MaximumAllowed,
                        IntPtr.Zero,
                        NativeMethods.SecurityImpersonationLevel.Impersonation,
                        NativeMethods.TokenType.Primary,
                        out var primaryToken))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Creating the S4U primary token failed.");
                    }

                    return primaryToken;
                }
            }
        }
        finally
        {
            processName.Dispose();
            packageName.Dispose();
            originName.Dispose();
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateTokenIdentity(SafeAccessTokenHandle token, string userName)
    {
        var expectedSid = (SecurityIdentifier)new NTAccount(Environment.MachineName, userName).Translate(typeof(SecurityIdentifier));
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        if (identity.User is null || !identity.User.Equals(expectedSid))
        {
            throw new SecurityException("The S4U token does not match the requested local app account.");
        }

        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            throw new SecurityException("Administrator accounts cannot run managed applications.");
        }
    }

    private static NativeBuffer CreateAuthenticationBuffer(string userName, string domainName)
    {
        var userBytes = System.Text.Encoding.Unicode.GetBytes(userName);
        var domainBytes = System.Text.Encoding.Unicode.GetBytes(domainName);
        var structureSize = Marshal.SizeOf<NativeMethods.Msv1S4ULogon>();
        var buffer = new NativeBuffer(structureSize + userBytes.Length + sizeof(char) + domainBytes.Length + sizeof(char));
        var userPointer = IntPtr.Add(buffer.Pointer, structureSize);
        var domainPointer = IntPtr.Add(userPointer, userBytes.Length + sizeof(char));
        Marshal.Copy(userBytes, 0, userPointer, userBytes.Length);
        Marshal.Copy(domainBytes, 0, domainPointer, domainBytes.Length);
        Marshal.StructureToPtr(new NativeMethods.Msv1S4ULogon
        {
            MessageType = NativeMethods.Msv1S4ULogonMessageType,
            UserPrincipalName = new NativeMethods.UnicodeString(userPointer, userBytes.Length),
            DomainName = new NativeMethods.UnicodeString(domainPointer, domainBytes.Length),
        }, buffer.Pointer, fDeleteOld: false);
        return buffer;
    }

    private static LsaStringBuffer CreateLsaString(string value) => new(value);

    private static void ThrowLsaError(uint status, int subStatus, string operation)
    {
        if (status == 0)
        {
            return;
        }

        var effectiveStatus = subStatus != 0 ? unchecked((uint)subStatus) : status;
        throw new Win32Exception(checked((int)NativeMethods.LsaNtStatusToWinError(effectiveStatus)), $"{operation} failed.");
    }

    private sealed class LsaStringBuffer : IDisposable
    {
        public LsaStringBuffer(string value)
        {
            Pointer = Marshal.StringToHGlobalAnsi(value);
            Value = new NativeMethods.LsaString
            {
                Length = checked((ushort)System.Text.Encoding.ASCII.GetByteCount(value)),
                MaximumLength = checked((ushort)(System.Text.Encoding.ASCII.GetByteCount(value) + 1)),
                Buffer = Pointer,
            };
        }

        private IntPtr Pointer { get; }
        public NativeMethods.LsaString Value;
        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }

    private sealed class NativeBuffer : IDisposable
    {
        public NativeBuffer(int length)
        {
            Length = length;
            Pointer = Marshal.AllocHGlobal(length);
            Marshal.Copy(new byte[length], 0, Pointer, length);
        }

        public IntPtr Pointer { get; }
        public int Length { get; }
        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }

    private sealed class SafeLsaHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private SafeLsaHandle() : base(ownsHandle: true) { }
        protected override bool ReleaseHandle() => NativeMethods.LsaDeregisterLogonProcess(handle) == 0;
    }

    private static class NativeMethods
    {
        internal const uint MaximumAllowed = 0x02000000;
        internal const uint Msv1S4ULogonMessageType = 12;

        internal enum SecurityLogonType : uint { Network = 3 }
        internal enum SecurityImpersonationLevel { Anonymous, Identification, Impersonation, Delegation }
        internal enum TokenType { Primary = 1, Impersonation }

        [StructLayout(LayoutKind.Sequential)]
        internal struct LsaString { internal ushort Length; internal ushort MaximumLength; internal IntPtr Buffer; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct UnicodeString
        {
            internal UnicodeString(IntPtr buffer, int byteLength)
            {
                Length = checked((ushort)byteLength);
                MaximumLength = checked((ushort)(byteLength + sizeof(char)));
                Buffer = buffer;
            }

            internal ushort Length;
            internal ushort MaximumLength;
            internal IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Msv1S4ULogon
        {
            internal uint MessageType;
            internal uint Flags;
            internal UnicodeString UserPrincipalName;
            internal UnicodeString DomainName;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Luid { internal uint LowPart; internal int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TokenSource
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] internal byte[] SourceName;
            internal Luid SourceIdentifier;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct QuotaLimits
        {
            internal UIntPtr PagedPoolLimit;
            internal UIntPtr NonPagedPoolLimit;
            internal UIntPtr MinimumWorkingSetSize;
            internal UIntPtr MaximumWorkingSetSize;
            internal UIntPtr PagefileLimit;
            internal long TimeLimit;
        }

        [DllImport("secur32.dll")]
        internal static extern uint LsaRegisterLogonProcess(ref LsaString logonProcessName, out SafeLsaHandle lsaHandle, out ulong securityMode);

        [DllImport("secur32.dll")]
        internal static extern uint LsaLookupAuthenticationPackage(SafeLsaHandle lsaHandle, ref LsaString packageName, out uint authenticationPackage);

        [DllImport("secur32.dll")]
        internal static extern uint LsaLogonUser(
            SafeLsaHandle lsaHandle,
            ref LsaString originName,
            SecurityLogonType logonType,
            uint authenticationPackage,
            IntPtr authenticationInformation,
            uint authenticationInformationLength,
            IntPtr localGroups,
            ref TokenSource sourceContext,
            out IntPtr profileBuffer,
            out uint profileBufferLength,
            out Luid logonId,
            out SafeAccessTokenHandle token,
            out QuotaLimits quotas,
            out int subStatus);

        [DllImport("secur32.dll")]
        internal static extern uint LsaFreeReturnBuffer(IntPtr buffer);

        [DllImport("secur32.dll")]
        internal static extern uint LsaDeregisterLogonProcess(IntPtr lsaHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllocateLocallyUniqueId(out Luid luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DuplicateTokenEx(
            SafeAccessTokenHandle existingToken,
            uint desiredAccess,
            IntPtr tokenAttributes,
            SecurityImpersonationLevel impersonationLevel,
            TokenType tokenType,
            out SafeAccessTokenHandle newToken);

        [DllImport("advapi32.dll")]
        internal static extern uint LsaNtStatusToWinError(uint status);
    }
}
