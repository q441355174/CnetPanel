using System.Runtime.InteropServices;

namespace Tests.Integration.Windows;

public sealed class WindowsNativeEntryPointTests
{
    [Fact]
    public void S4UAndProcessCreationEntryPoints_AreAvailable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AssertExports("secur32.dll", "LsaRegisterLogonProcess", "LsaLookupAuthenticationPackage", "LsaLogonUser", "LsaFreeReturnBuffer", "LsaDeregisterLogonProcess");
        AssertExports("advapi32.dll", "AllocateLocallyUniqueId", "DuplicateTokenEx", "LsaNtStatusToWinError", "CreateProcessAsUserW");
        AssertExports("kernel32.dll", "CreatePipe", "SetHandleInformation", "ResumeThread", "TerminateProcess", "CloseHandle");
    }

    private static void AssertExports(string libraryName, params string[] entryPoints)
    {
        var library = NativeLibrary.Load(libraryName);
        try
        {
            foreach (var entryPoint in entryPoints)
            {
                Assert.True(NativeLibrary.TryGetExport(library, entryPoint, out _), $"Missing {libraryName}!{entryPoint}.");
            }
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }
}
