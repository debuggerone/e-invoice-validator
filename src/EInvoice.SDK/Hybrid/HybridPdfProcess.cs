using System.Diagnostics;
using System.Globalization;

namespace EInvoice.SDK.Hybrid;

internal static class HybridPdfProcess
{
    internal static ProcessStartInfo Command(string executable, TimeSpan timeout, long maxFileBytes, bool java = false)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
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
        if (java)
            start.Environment["JAVA_TOOL_OPTIONS"] = "-XX:ActiveProcessorCount=2 -XX:+UseSerialGC -XX:MaxMetaspaceSize=256m -XX:ReservedCodeCacheSize=128m";
        return start;
    }
}
