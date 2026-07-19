using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using CnetPanel.Shared.Platform;
using Microsoft.Win32.SafeHandles;

namespace CnetPanel.Worker.Windows;

internal sealed class WindowsS4UProcess : IDisposable
{
    private WindowsS4UProcess(Process process, StreamReader standardOutput, StreamReader standardError)
    {
        Process = process;
        StandardOutput = standardOutput;
        StandardError = standardError;
    }

    public Process Process { get; }
    public StreamReader StandardOutput { get; }
    public StreamReader StandardError { get; }

    [SupportedOSPlatform("windows")]
    public static WindowsS4UProcess Start(
        WindowsWorkerLaunchRequest request,
        WindowsJobObject job,
        IReadOnlyDictionary<string, string> environmentVariables)
    {
        using var token = WindowsS4ULogon.AcquirePrimaryToken(request.RunAsIdentity);
        var environment = BuildEnvironmentBlock(request.RunAsIdentity, environmentVariables);
        var stdoutRead = CreateOutputPipe(out var stdoutWrite);
        var stderrRead = CreateOutputPipe(out var stderrWrite);
        var processInformation = default(NativeMethods.ProcessInformation);
        try
        {
            var startupInformation = new NativeMethods.StartupInformation
            {
                Size = Marshal.SizeOf<NativeMethods.StartupInformation>(),
                Flags = NativeMethods.StartfUseStdHandles,
                StandardInput = IntPtr.Zero,
                StandardOutput = stdoutWrite.DangerousGetHandle(),
                StandardError = stderrWrite.DangerousGetHandle(),
            };
            var commandLine = new StringBuilder(WindowsCommandLine.Build(request.ExecutablePath, request.Arguments));
            if (!NativeMethods.CreateProcessAsUser(
                token,
                request.ExecutablePath,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                inheritHandles: true,
                NativeMethods.CreateSuspended | NativeMethods.CreateUnicodeEnvironment,
                environment,
                request.WorkingDirectory,
                ref startupInformation,
                out processInformation))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Creating the low-privilege application process failed.");
            }

            stdoutWrite.Dispose();
            stderrWrite.Dispose();
            var process = Process.GetProcessById(checked((int)processInformation.ProcessId));
            _ = process.Handle;
            try
            {
                job.AddProcess(processInformation.Process);
                if (NativeMethods.ResumeThread(processInformation.Thread) == uint.MaxValue)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Resuming the low-privilege application process failed.");
                }
            }
            catch
            {
                NativeMethods.TerminateProcess(processInformation.Process, 1);
                process.Dispose();
                throw;
            }

            // ponytail: CreatePipe handles are synchronous; FileStream must not request async I/O.
            return new WindowsS4UProcess(
                process,
                new StreamReader(new FileStream(stdoutRead, FileAccess.Read, 4096, isAsync: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true),
                new StreamReader(new FileStream(stderrRead, FileAccess.Read, 4096, isAsync: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true));
        }
        catch
        {
            stdoutRead.Dispose();
            stderrRead.Dispose();
            throw;
        }
        finally
        {
            stdoutWrite.Dispose();
            stderrWrite.Dispose();
            Marshal.FreeHGlobal(environment);
            if (processInformation.Thread != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(processInformation.Thread);
            }

            if (processInformation.Process != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(processInformation.Process);
            }
        }
    }

    public void Dispose()
    {
        StandardOutput.Dispose();
        StandardError.Dispose();
        Process.Dispose();
    }

    private static SafeFileHandle CreateOutputPipe(out SafeFileHandle writeHandle)
    {
        var attributes = new NativeMethods.SecurityAttributes
        {
            Length = Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
            InheritHandle = true,
        };
        if (!NativeMethods.CreatePipe(out var readHandle, out writeHandle, ref attributes, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Creating an application log pipe failed.");
        }

        if (!NativeMethods.SetHandleInformation(readHandle, NativeMethods.HandleFlagInherit, 0))
        {
            readHandle.Dispose();
            writeHandle.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Restricting an application log pipe failed.");
        }

        return readHandle;
    }

    private static IntPtr BuildEnvironmentBlock(string userName, IReadOnlyDictionary<string, string> additions)
    {
        var environment = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry pair in Environment.GetEnvironmentVariables())
        {
            environment[(string)pair.Key] = (string)pair.Value!;
        }

        foreach (var pair in additions)
        {
            environment[pair.Key] = pair.Value;
        }

        environment["USERNAME"] = userName;
        environment["USERDOMAIN"] = Environment.MachineName;
        var block = string.Join('\0', environment.Select(pair => $"{pair.Key}={pair.Value}")) + "\0\0";
        return Marshal.StringToHGlobalUni(block);
    }

    private static class NativeMethods
    {
        internal const uint CreateSuspended = 0x00000004;
        internal const uint CreateUnicodeEnvironment = 0x00000400;
        internal const uint StartfUseStdHandles = 0x00000100;
        internal const uint HandleFlagInherit = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        internal struct SecurityAttributes
        {
            internal int Length;
            internal IntPtr SecurityDescriptor;
            [MarshalAs(UnmanagedType.Bool)] internal bool InheritHandle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct StartupInformation
        {
            internal int Size;
            internal string? Reserved;
            internal string? Desktop;
            internal string? Title;
            internal uint X;
            internal uint Y;
            internal uint XSize;
            internal uint YSize;
            internal uint XCountChars;
            internal uint YCountChars;
            internal uint FillAttribute;
            internal uint Flags;
            internal ushort ShowWindow;
            internal ushort Reserved2;
            internal IntPtr ReservedPointer;
            internal IntPtr StandardInput;
            internal IntPtr StandardOutput;
            internal IntPtr StandardError;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ProcessInformation
        {
            internal IntPtr Process;
            internal IntPtr Thread;
            internal uint ProcessId;
            internal uint ThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreatePipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, ref SecurityAttributes pipeAttributes, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreateProcessAsUser(
            SafeAccessTokenHandle token,
            string applicationName,
            StringBuilder commandLine,
            IntPtr processAttributes,
            IntPtr threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags,
            IntPtr environment,
            string currentDirectory,
            ref StartupInformation startupInformation,
            out ProcessInformation processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
    }
}
