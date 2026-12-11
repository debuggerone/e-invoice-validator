// Runs hybrid PDF processing with bounded process resources.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The hybrid Job Object launcher requires Windows.");
if (args.Length < 4 || !long.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds is < 1 or > 3600 ||
    !long.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var memory) || memory is < 134217728 or > 17179869184)
    throw new ArgumentException("Expected CPU seconds, memory bytes, --, and an absolute executable path.");

Process? parent = null;
var separator = 2;
if (args[2] == "--parent")
{
    if (args.Length < 7 || !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0 ||
        !long.TryParse(args[4], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
        throw new ArgumentException("Invalid supervisor identity.");
    parent = Process.GetProcessById(pid);
    if (parent.HasExited || parent.StartTime.ToUniversalTime().Ticks != ticks)
        throw new InvalidOperationException("Supervisor is unavailable or has changed.");
    separator = 5;
}
using var parentProcess = parent;
if (args.Length <= separator + 1 || args[separator] != "--" || !Path.IsPathFullyQualified(args[separator + 1]))
    throw new ArgumentException("Expected CPU seconds, memory bytes, --, and an absolute executable path.");
using var job = Job.Create(seconds, memory);
var start = new ProcessStartInfo(args[separator + 1])
{
    UseShellExecute = false,
    CreateNoWindow = true,
    RedirectStandardOutput = true,
    RedirectStandardError = true
};
foreach (var argument in args.Skip(separator + 2)) start.ArgumentList.Add(argument);
using var child = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the PDF tool.");
var stdout = child.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput());
var stderr = child.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError());
var exit = child.WaitForExitAsync();
if (parentProcess is not null)
{
    var supervisorExit = parentProcess.WaitForExitAsync();
    if (await Task.WhenAny(exit, supervisorExit) == supervisorExit && !exit.IsCompleted)
    {
        job.Dispose();
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        await exit;
        return 3;
    }
}
await exit;
await Task.WhenAll(stdout, stderr);
var exitCode = child.ExitCode;
Environment.Exit(exitCode);
return exitCode;

internal static class Job
{
    private const uint LimitJobTime = 0x4, LimitActiveProcesses = 0x8, LimitJobMemory = 0x200, KillOnClose = 0x2000;
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(Microsoft.Win32.SafeHandles.SafeFileHandle job, int informationClass, ref ExtendedLimit information, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(Microsoft.Win32.SafeHandles.SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static Microsoft.Win32.SafeHandles.SafeFileHandle Create(long seconds, long memory)
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job.IsInvalid)
        {
            job.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        try
        {
            var limits = new ExtendedLimit
            {
                BasicLimitInformation = new BasicLimit
                {
                    PerJobUserTimeLimit = checked(seconds * TimeSpan.TicksPerSecond),
                    LimitFlags = LimitJobTime | LimitActiveProcesses | LimitJobMemory | KillOnClose,
                    ActiveProcessLimit = 32
                },
                JobMemoryLimit = (UIntPtr)checked((ulong)memory)
            };
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimit>()) ||
                !AssignProcessToJobObject(job, GetCurrentProcess()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return job;
        }
        catch { job.Dispose(); throw; }
    }
}
