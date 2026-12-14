using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ForgeControl.Services;

/// <summary>
/// Programs ForgeControl starts that must not outlive it (the Slicer tab's slicer). They go into a Windows job that
/// ends them when ForgeControl ends, however it ends: a normal exit, an update closing it, or a crash. Before this, an
/// update that closed ForgeControl while the slicer was showing a question (its Restore box) left that slicer running
/// hidden, one more after each update.
/// </summary>
public static class ChildJob
{
    static readonly Lazy<IntPtr> Job = new(NewJob);

    /// <summary>Puts <paramref name="p"/> in the job. A failure is logged and changes nothing else.</summary>
    public static void Attach(Process p)
    {
        try
        {
            if (!Assign(Job.Value, p))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch (Exception e) { Log.Warn($"Couldn't tie {p.ProcessName} to ForgeControl; it may keep running if ForgeControl stops", e); }
    }

    /// <summary>A job that ends every program in it when its last handle closes (zero if Windows refuses one). The
    /// app's own job is never closed: its handle closes when ForgeControl ends, and that ends the programs in it.</summary>
    public static IntPtr NewJob()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)size))
            {
                CloseHandle(job);
                return IntPtr.Zero;
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        return job;
    }

    public static bool Assign(IntPtr job, Process p) => job != IntPtr.Zero && AssignProcessToJobObject(job, p.Handle);

    public static void Close(IntPtr job) { if (job != IntPtr.Zero) CloseHandle(job); }

    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    const int JobObjectExtendedLimitInformation = 9;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);
}
