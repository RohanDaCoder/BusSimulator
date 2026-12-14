# run-capped.ps1 - launch a process under a hard per-process commit cap (Windows Job Object).
# The test suite / game can balloon RAM while converting the BSN set (thousands of
# meshes retained in caches); this wrapper bounds it so a runaway can never starve
# the machine. Exceeding the cap surfaces as allocation failure in the child (loud,
# not silent) - that is intentional evidence, not a bug in the wrapper.
#
# Usage:
#   pwsh tools/run-capped.ps1 -Exe <godot-console-exe> -ArgList '--headless','--path','game',... [-CapGB 4] [-TimeoutSec 1200]
# Exit code: the child's exit code, or 124 on timeout-kill.

param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string[]]$ArgList,
    [long]$CapGB = 4,
    [int]$TimeoutSec = 0
)

$ErrorActionPreference = 'Stop'

$code = @'
using System;
using System.Runtime.InteropServices;

namespace RamCap
{
    public static class Job
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BASIC_LIMIT
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EXTENDED_LIMIT
        {
            public IO_COUNTERS IoInfo;
            public BASIC_LIMIT BasicLimitInformation;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint infoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JobObjectLimitProcessMemory = 0x00000100;

        public static IntPtr ApplyLimit(IntPtr processHandle, ulong capBytes)
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObject failed");
            EXTENDED_LIMIT info = new EXTENDED_LIMIT();
            info.BasicLimitInformation.LimitFlags = JobObjectLimitProcessMemory;
            info.ProcessMemoryLimit = (UIntPtr)capBytes;
            int size = Marshal.SizeOf(typeof(EXTENDED_LIMIT));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, buffer, false);
                if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, buffer, (uint)size))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SetInformationJobObject failed");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            if (!AssignProcessToJobObject(job, processHandle))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "AssignProcessToJobObject failed");
            return job;
        }
    }
}
'@

Add-Type -TypeDefinition $code

$proc = Start-Process -FilePath $Exe -ArgumentList $ArgList -PassThru -NoNewWindow
$job = [RamCap.Job]::ApplyLimit($proc.Handle, [uint64]($CapGB * 1GB))
Write-Host "[run-capped] pid=$($proc.Id) cap=${CapGB}GB"

if ($TimeoutSec -gt 0) {
    try {
        Wait-Process -Id $proc.Id -Timeout $TimeoutSec -ErrorAction Stop
    }
    catch {
        Write-Host "[run-capped] TIMEOUT after ${TimeoutSec}s - killing"
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        exit 124
    }
}
else {
    $proc.WaitForExit()
}

exit $proc.ExitCode
