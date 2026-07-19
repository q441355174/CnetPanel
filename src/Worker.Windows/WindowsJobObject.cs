using System.ComponentModel;
using System.Runtime.InteropServices;
using CnetPanel.Shared.Platform;
using Microsoft.Win32.SafeHandles;

namespace CnetPanel.Worker.Windows;

internal sealed class WindowsJobObject : IDisposable
{
    private readonly SafeJobHandle handle;

    public WindowsJobObject()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Job Objects require Windows.");
        }

        handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void ApplyResourceLimits(ResourceLimits? limits)
    {
        var memoryLimitMb = limits?.MemoryLimitMb;
        var cpuLimitPercent = limits?.CpuLimitPercent;
        if (cpuLimitPercent is <= 0 or > 100 || memoryLimitMb is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits));
        }

        // ponytail: skip SetInformation when no limits; CPU rate with flags=0 is ERROR_INVALID_PARAMETER.
        if (memoryLimitMb is not null)
        {
            var memoryLimits = new NativeMethods.JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new NativeMethods.JobObjectBasicLimitInformation
                {
                    LimitFlags = NativeMethods.JobObjectLimitProcessMemory,
                },
                ProcessMemoryLimit = new UIntPtr(checked((ulong)memoryLimitMb.Value * 1024UL * 1024UL)),
            };
            SetInformation(NativeMethods.JobObjectInfoClass.ExtendedLimitInformation, ref memoryLimits);
        }

        if (cpuLimitPercent is not null)
        {
            var cpuLimits = new NativeMethods.JobObjectCpuRateControlInformation
            {
                ControlFlags = NativeMethods.JobObjectCpuRateControlEnable | NativeMethods.JobObjectCpuRateControlHardCap,
                CpuRate = checked((uint)cpuLimitPercent.Value * 100),
            };
            SetInformation(NativeMethods.JobObjectInfoClass.CpuRateControlInformation, ref cpuLimits);
        }
    }

    public void AddProcess(IntPtr processHandle)
    {
        if (!NativeMethods.AssignProcessToJobObject(handle, processHandle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Terminate(int exitCode)
    {
        if (!NativeMethods.TerminateJobObject(handle, unchecked((uint)exitCode)))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Dispose() => handle.Dispose();

    private void SetInformation<T>(NativeMethods.JobObjectInfoClass informationClass, ref T information)
        where T : struct
    {
        var size = Marshal.SizeOf<T>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(information, buffer, false);
            if (!NativeMethods.SetInformationJobObject(handle, informationClass, buffer, (uint)size))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static class NativeMethods
    {
        internal const uint JobObjectLimitProcessMemory = 0x00000100;
        internal const uint JobObjectCpuRateControlEnable = 0x00000001;
        internal const uint JobObjectCpuRateControlHardCap = 0x00000004;

        internal enum JobObjectInfoClass
        {
            ExtendedLimitInformation = 9,
            CpuRateControlInformation = 15,
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JobObjectBasicLimitInformation
        {
            internal long PerProcessUserTimeLimit;
            internal long PerJobUserTimeLimit;
            internal uint LimitFlags;
            internal UIntPtr MinimumWorkingSetSize;
            internal UIntPtr MaximumWorkingSetSize;
            internal uint ActiveProcessLimit;
            internal UIntPtr Affinity;
            internal uint PriorityClass;
            internal uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct IoCounters
        {
            internal ulong ReadOperationCount;
            internal ulong WriteOperationCount;
            internal ulong OtherOperationCount;
            internal ulong ReadTransferCount;
            internal ulong WriteTransferCount;
            internal ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JobObjectExtendedLimitInformation
        {
            internal JobObjectBasicLimitInformation BasicLimitInformation;
            internal IoCounters IoInfo;
            internal UIntPtr ProcessMemoryLimit;
            internal UIntPtr JobMemoryLimit;
            internal UIntPtr PeakProcessMemoryUsed;
            internal UIntPtr PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JobObjectCpuRateControlInformation
        {
            internal uint ControlFlags;
            internal uint CpuRate;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern SafeJobHandle CreateJobObject(IntPtr jobAttributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetInformationJobObject(SafeJobHandle job, JobObjectInfoClass informationClass, IntPtr information, uint informationLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AssignProcessToJobObject(SafeJobHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateJobObject(SafeJobHandle job, uint exitCode);
    }

    // ponytail: concrete SafeHandle required; abstract SafeHandle cannot be a P/Invoke return.
    private sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private SafeJobHandle() : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => NativeMethodsClose.CloseHandle(handle);

        private static class NativeMethodsClose
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}
