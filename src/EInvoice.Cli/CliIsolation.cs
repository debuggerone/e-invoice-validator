// Supervises complete ERP CLI operations, including input, generation and validation.

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class CliIsolation
{
    internal const string WorkerFlag = "--erp-isolated-worker";
    private const int MaxStdout = 60_000_000, MaxStderr = 4_000_000;
    internal static bool Applies(string[] args) => args.Length > 0 && (args[0] switch
    {
        "issue-xml" or "issue-xml-batch" => args.Length == 5,
        "issue-pdf" => args.Length is >= 11 and <= 13,
        "issue-existing-pdf" => args.Length == 13,
        "embed-pdf" => args.Length == 10,
        "compare-pdf" => args.Length is >= 7 and <= 9,
        "extract-pdf" => args.Length is >= 6 and <= 8,
        "render-html" => args.Length is >= 4 and <= 7,
        "doctor" => args.Length == 2,
        "provision-offline" => args.Length == 4,
        "offline" => true,
        _ => false
    });

    internal static async Task<int> RunAsync(string[] args)
    {
        Process? process = null;
        var started = false;
        var childDrained = false;
        string? cgroup = null;
        AnonymousPipeServerStream? lifeline = null;
        try
        {
            var secondsText = Environment.GetEnvironmentVariable("EINVOICE_CLI_TIMEOUT_SECONDS");
            var seconds = 300;
            if (secondsText is not null && (!int.TryParse(secondsText, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 1 or > 900))
                throw new ArgumentException("EINVOICE_CLI_TIMEOUT_SECONDS must be between 1 and 900.");
            var memoryText = Environment.GetEnvironmentVariable("EINVOICE_CLI_MEMORY_MIB");
            var memoryMiB = 8192;
            if (memoryText is not null && (!int.TryParse(memoryText, NumberStyles.None, CultureInfo.InvariantCulture, out memoryMiB) || memoryMiB is < 1024 or > 16384))
                throw new ArgumentException("EINVOICE_CLI_MEMORY_MIB must be between 1024 and 16384.");
            var heapText = Environment.GetEnvironmentVariable("EINVOICE_CLI_HEAP_MIB");
            var heapMiB = 768;
            if (heapText is not null && (!int.TryParse(heapText, NumberStyles.None, CultureInfo.InvariantCulture, out heapMiB) || heapMiB is < 128 or > 4096))
                throw new ArgumentException("EINVOICE_CLI_HEAP_MIB must be between 128 and 4096.");
            if (heapMiB >= memoryMiB) throw new ArgumentException("Managed heap limit must be below the process memory limit.");
            var memoryBytes = (long)memoryMiB * 1024 * 1024;
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The CLI executable path is unavailable.");
            if (!Path.IsPathFullyQualified(executable)) throw new InvalidOperationException("An absolute CLI executable is required.");
            var appArguments = new List<string>();
            if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var assembly = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrEmpty(assembly) || !Path.IsPathFullyQualified(assembly)) throw new InvalidOperationException("The CLI assembly path is unavailable.");
                appArguments.Add(assembly);
            }
            appArguments.Add(WorkerFlag);
            appArguments.AddRange(args);
            string launcher;
            var launcherArguments = new List<string>();
            if (OperatingSystem.IsLinux())
            {
                launcher = "/usr/bin/setsid";
                if (!File.Exists(launcher) || !File.Exists("/usr/bin/prlimit")) throw new InvalidOperationException("setsid and prlimit are required for CLI resource limits.");
                var cgroupRoot = Environment.GetEnvironmentVariable("EINVOICE_CLI_CGROUP_ROOT");
                if (string.IsNullOrEmpty(cgroupRoot) && GetEffectiveUserId() == 0)
                    throw new InvalidOperationException("A delegated cgroup is required when the CLI runs as root.");
                lifeline = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
                launcherArguments.AddRange(["--wait", "/bin/bash", "-c",
                    "fd=$1; shift; (while IFS= read -r -n 1 -u \"$fd\" ignored; do :; done; kill -KILL -- \"-$$\") & guard=$!; \"$@\"; code=$?; kill \"$guard\" 2>/dev/null || :; wait \"$guard\" 2>/dev/null || :; exit \"$code\"",
                    "einvoice-watch", lifeline.GetClientHandleAsString()]);
                if (!string.IsNullOrEmpty(cgroupRoot))
                {
                    if (!Path.IsPathFullyQualified(cgroupRoot) || !Directory.Exists(cgroupRoot)) throw new ArgumentException("A delegated absolute cgroup root is required.");
                    cgroup = Path.Combine(cgroupRoot, "einvoice-cli-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(cgroup);
                    File.WriteAllText(Path.Combine(cgroup, "memory.max"), memoryBytes.ToString(CultureInfo.InvariantCulture));
                    File.WriteAllText(Path.Combine(cgroup, "memory.swap.max"), "0");
                    File.WriteAllText(Path.Combine(cgroup, "pids.max"), "128");
                    File.WriteAllText(Path.Combine(cgroup, "cpu.max"), "200000 100000");
                    launcherArguments.AddRange(["/bin/sh", "-c", "printf '%s' \"$$\" > \"$1/cgroup.procs\" || exit 125; shift; exec \"$@\"", "einvoice-cgroup", cgroup]);
                }
                launcherArguments.AddRange(["/usr/bin/prlimit", "--as=" + memoryBytes.ToString(CultureInfo.InvariantCulture),
                    "--cpu=" + seconds.ToString(CultureInfo.InvariantCulture), "--fsize=1073741824", "--nofile=1024"]);
                if (cgroup is null) launcherArguments.Add("--nproc=128");
                launcherArguments.AddRange(["--core=0", "--", executable]);
            }
            else if (OperatingSystem.IsWindows())
            {
                var limiter = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_LIMITER");
                if (string.IsNullOrEmpty(limiter))
                    limiter = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "hybrid-limiter", "EInvoice.Hybrid.Limiter.exe"));
                if (!Path.IsPathFullyQualified(limiter) || !File.Exists(limiter)) throw new InvalidOperationException("An absolute Windows Job Object limiter is required.");
                launcher = limiter;
                using var parent = Process.GetCurrentProcess();
                launcherArguments.AddRange([seconds.ToString(CultureInfo.InvariantCulture), memoryBytes.ToString(CultureInfo.InvariantCulture),
                    "--parent", parent.Id.ToString(CultureInfo.InvariantCulture), parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), "--", executable]);
            }
            else
                throw new PlatformNotSupportedException("ERP CLI process limits are supported on Linux and Windows.");
            launcherArguments.AddRange(appArguments);
            var start = new ProcessStartInfo(launcher)
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true
            };
            foreach (var argument in launcherArguments) start.ArgumentList.Add(argument);
            // The processing child does not inherit application credentials or runtime injection variables.
            start.Environment.Clear();
            foreach (var name in new[] { "PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_X86", "JAVA_HOME", "LD_LIBRARY_PATH", "LANG", "LC_ALL",
                "EINVOICE_VALIDATION_WORKER", "EINVOICE_RULE_PUBLIC_KEY_PATH", "EINVOICE_RULE_SIGNATURE_PATH", "EINVOICE_STDIN_TIMEOUT_SECONDS", "EINVOICE_HYBRID_LIMITER", "EINVOICE_IDEMPOTENCY_PATH", "EINVOICE_IDEMPOTENCY_KEY", "EINVOICE_IDEMPOTENCY_MODE",
                "EINVOICE_ACTIVATION_SCOPE", "EINVOICE_ACTIVATION_METADATA_PATH", "EINVOICE_ACTIVATION_SIGNATURE_PATH", "EINVOICE_ACTIVATION_KEY_PATH", "EINVOICE_ACTIVATION_STATE_PATH",
                "EINVOICE_QPDF_PATH", "EINVOICE_VERAPDF_PATH", "EINVOICE_GHOSTSCRIPT_PATH", "EINVOICE_PDFTOTEXT_PATH", "EINVOICE_HYBRID_ICC_PATH", "EINVOICE_HYBRID_FONT_PATH", "EINVOICE_HYBRID_WORK_PATH" })
            {
                var value = Environment.GetEnvironmentVariable(name);
                if (value is not null) start.Environment[name] = value;
            }
            if (OperatingSystem.IsWindows() && !start.Environment.ContainsKey("EINVOICE_HYBRID_LIMITER"))
                start.Environment["EINVOICE_HYBRID_LIMITER"] = launcher;
            start.Environment["EINVOICE_CLI_WORKER"] = "1";
            start.Environment["DOTNET_GCHeapHardLimit"] = ((long)heapMiB * 1024 * 1024).ToString("X", CultureInfo.InvariantCulture);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            process = new Process { StartInfo = start };
            if (!process.Start()) throw new InvalidOperationException("CLI worker failed to start.");
            started = true;
            lifeline?.DisposeLocalCopyOfClientHandle();
            var child = process;
            async Task PumpInput()
            {
                try { await Console.OpenStandardInput().CopyToAsync(child.StandardInput.BaseStream, deadline.Token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
                finally { try { child.StandardInput.Close(); } catch (Exception ex) when (ex is InvalidOperationException or IOException) { } }
            }
            _ = PumpInput();
            var stdout = ReadBoundedAsync(process.StandardOutput.BaseStream, MaxStdout, deadline.Token);
            var stderr = ReadBoundedAsync(process.StandardError.BaseStream, MaxStderr, deadline.Token);
            var exited = process.WaitForExitAsync(deadline.Token);
            var pending = new List<Task> { stdout, stderr, exited };
            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending).WaitAsync(deadline.Token).ConfigureAwait(false);
                pending.Remove(completed);
                await completed.ConfigureAwait(false);
            }
            childDrained = true;
            if (process.ExitCode is not (0 or 2 or 3 or 64)) throw new InvalidOperationException("The isolated CLI worker failed.");
            await Console.OpenStandardOutput().WriteAsync(await stdout, deadline.Token).AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
            await Console.OpenStandardError().WriteAsync(await stderr, deadline.Token).AsTask().WaitAsync(deadline.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (process is not null && started)
            {
                if (OperatingSystem.IsLinux() && !childDrained) _ = KillProcessGroup(-process.Id, 9);
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = "cli-isolation", message = "The bounded CLI operation could not complete." }));
            return 3;
        }
        finally
        {
            process?.Dispose();
            lifeline?.Dispose();
            if (cgroup is not null)
            {
                try { File.WriteAllText(Path.Combine(cgroup, "cgroup.kill"), "1"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                try { Directory.Delete(cgroup); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, int maximum, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + count > maximum) throw new InvalidDataException("CLI worker output exceeds its limit.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int KillProcessGroup(int pid, int signal);
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();
}
