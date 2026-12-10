// Coordinates external processes used for hybrid PDF operations.

using System.Diagnostics;
using System.Globalization;

namespace EInvoice.SDK.Hybrid;

internal static class HybridPdfProcess
{
    internal static TimeSpan Remaining(Stopwatch clock, TimeSpan budget)
    {
        var remaining = budget - clock.Elapsed;
        return remaining > TimeSpan.Zero ? remaining : throw new TimeoutException("Hybrid PDF operation exceeded its time limit.");
    }
    internal static ProcessStartInfo Command(string executable, TimeSpan timeout, long maxFileBytes, bool java = false)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (OperatingSystem.IsLinux())
        {
            start.FileName = "/usr/bin/prlimit";
            start.ArgumentList.Add("--as=" + (java ? "6442450944" : "1073741824"));
            start.ArgumentList.Add("--cpu=" + Math.Max(1L, (long)Math.Ceiling(timeout.TotalSeconds)).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--fsize=" + maxFileBytes.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--core=0");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(executable);
        }
        else if (OperatingSystem.IsWindows())
        {
            var launcher = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_LIMITER");
            if (string.IsNullOrWhiteSpace(launcher) || !Path.IsPathFullyQualified(launcher) || !File.Exists(launcher))
                throw new InvalidOperationException("EINVOICE_HYBRID_LIMITER must identify the trusted Windows Job Object launcher.");
            start.FileName = launcher;
            start.ArgumentList.Add(Math.Max(1L, (long)Math.Ceiling(timeout.TotalSeconds)).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(java ? "6442450944" : "1073741824");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(executable);
        }
        else if (OperatingSystem.IsMacOS())
        {
            // Positional parameters are never evaluated as shell source.
            start.FileName = "/bin/bash";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("ulimit -t \"$1\" && ulimit -f \"$2\" && ulimit -v \"$3\" && ulimit -c 0 && shift 3 && exec \"$@\"");
            start.ArgumentList.Add("hybrid-pdf-limiter");
            start.ArgumentList.Add(Math.Max(1L, (long)Math.Ceiling(timeout.TotalSeconds)).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(Math.Max(1L, maxFileBytes / 1024).ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(java ? "6291456" : "1048576");
            start.ArgumentList.Add(executable);
        }
        else
            throw new PlatformNotSupportedException("Hybrid PDF process resource limits are not configured for this operating system.");
        if (java)
            start.Environment["JAVA_TOOL_OPTIONS"] = "-Xms32m -Xmx512m -XX:ActiveProcessorCount=2 -XX:+UseSerialGC -XX:MaxMetaspaceSize=256m -XX:CompressedClassSpaceSize=128m -XX:ReservedCodeCacheSize=128m";
        return start;
    }
}
