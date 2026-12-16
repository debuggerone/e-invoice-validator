// Supervises complete ERP CLI operations, including input, generation and validation.

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class CliIsolation
{
    internal const string WorkerFlag = "--erp-isolated-worker";
    private const int MaxStdout = 60_000_000, MaxStderr = 4_000_000;
    internal static bool Applies(string[] args) => args.Length > 0 && (args[0] switch
    {
        "issue-xml" => args.Length == 5,
        "issue-xml-batch" => args.Length == 5 || (args.Length == 6 && args[5] == "--large-input"),
        "inspect" => args.Length == 3 && args[2] == "--large-input",
        "convert" => args.Length is 5 or 6 && args.Skip(4).Contains("--large-input", StringComparer.Ordinal),
        "issue-pdf" => args.Length is >= 11 and <= 13,
        "issue-existing-pdf" => args.Length == 13,
        "embed-pdf" => args.Length == 10,
        "compare-pdf" => args.Length is >= 7 and <= 9,
        "extract-pdf" => args.Length is >= 6 and <= 8,
        "render-html" => args.Length is >= 4 and <= 7,
        "oioubl" or "netherlands" or "belgium" or "denmark" or "norway" => true,
        "doctor" => args.Length == 2,
        "provision-offline" => args.Length == 4,
        "offline" => true,
        _ => false
    });

    // Do not drain a caller's stdin unless the selected command actually reads it.
    private static bool UsesStandardInput(string[] args)
    {
        if (args.Length == 0) return false;
        if (args[0] == "offline")
        {
            if (args.Length < 6) return false;
            return args[4] switch
            {
                "issue-xml" or "issue-xml-batch" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or "compare-pdf" or "extract-pdf" => args[5] == "-",
                "render-html" => args.Length > 6 && args[6] == "-",
                _ => false
            };
        }
        return args[0] switch
        {
            "oioubl" or "netherlands" or "belgium" or "denmark" or "norway" => args.Length > 3 && args[3] == "-",
            "issue-xml" or "issue-xml-batch" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" => args.Length > 3 && args[3] == "-",
            "compare-pdf" or "extract-pdf" => args.Length > 1 && args[1] == "-",
            "render-html" => args.Length > 2 && args[2] == "-",
            _ => false
        };
    }

    // File destinations are promoted only after the isolated command has finished and its
    // bounded output streams have been drained. The worker never receives the final path.
    private static (int Index, bool Batch) IssuanceOutput(string[] args)
    {
        if (args.Length == 0) return (-1, false);
        if (args[0] == "offline" && args.Length > 4)
            return args[4] switch
            {
                "issue-xml" or "issue-pdf" when args.Length > 6 => (6, false),
                "issue-xml-batch" when args.Length > 6 => (6, true),
                "issue-existing-pdf" or "embed-pdf" when args.Length > 7 => (7, false),
                _ => (-1, false)
            };
        return args[0] switch
        {
            "oioubl" or "netherlands" or "belgium" or "denmark" or "norway" when args.Length > 4 && args[2] != "validate" => (4,false),
            "issue-xml" or "issue-pdf" when args.Length > 4 => (4, false),
            "issue-xml-batch" when args.Length > 4 => (4, true),
            "issue-existing-pdf" or "embed-pdf" when args.Length > 5 => (5, false),
            _ => (-1, false)
        };
    }

    internal static async Task<int> RunAsync(string[] args)
    {
        Process? process = null;
        var started = false;
        var childDrained = false;
        var parentGuardTriggered = false;
        string? debugDiagnostic = null;
        string? cgroup = null;
        string? stagedOutput = null;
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
            string launcher;
            var launcherArguments = new List<string>();
            if (OperatingSystem.IsLinux())
            {
                launcher = "/usr/bin/setsid";
                if (!File.Exists(launcher) || !File.Exists("/usr/bin/prlimit")) throw new InvalidOperationException("setsid and prlimit are required for CLI resource limits.");
                var cgroupRoot = Environment.GetEnvironmentVariable("EINVOICE_CLI_CGROUP_ROOT");
                if (string.IsNullOrEmpty(cgroupRoot) && GetEffectiveUserId() == 0)
                    throw new InvalidOperationException("A delegated cgroup is required when the CLI runs as root.");
                // Guard the process group using the parent's PID and Linux start time.
                // Anonymous handles are not guaranteed to survive Process.Start on Unix.
                var parentPid = Environment.ProcessId;
                var parentStat = File.ReadAllText($"/proc/{parentPid}/stat");
                var statEnd = parentStat.LastIndexOf(')');
                if (statEnd < 0) throw new InvalidDataException("Invalid parent process identity.");
                var statFields = parentStat[(statEnd + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (statFields.Length < 20 || !ulong.TryParse(statFields[19], NumberStyles.None, CultureInfo.InvariantCulture, out var parentStart))
                    throw new InvalidDataException("Invalid parent process start time.");
                launcherArguments.AddRange(["--wait", "/bin/bash", "-c",
                    "parent=$1; expected=$2; shift 2; (while :; do IFS= read -r stat < \"/proc/$parent/stat\" || break; stat=${stat##*) }; set -- $stat; [ \"${20}\" = \"$expected\" ] || break; sleep 0.2; done; printf \"EINVOICE_PARENT_GONE\\n\" >&2; kill -KILL -- \"-$$\") & guard=$!; \"$@\"; code=$?; kill \"$guard\" 2>/dev/null || :; wait \"$guard\" 2>/dev/null || :; exit \"$code\"",
                    "einvoice-watch", parentPid.ToString(CultureInfo.InvariantCulture), parentStart.ToString(CultureInfo.InvariantCulture)]);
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
                // CoreCLR reserves a large sparse virtual address range even with a
                // bounded managed heap. Limit writable data separately from that reservation.
                var addressSpaceBytes = checked(memoryBytes * 16);
                launcherArguments.AddRange(["/usr/bin/prlimit", "--as=" + addressSpaceBytes.ToString(CultureInfo.InvariantCulture),
                    "--data=" + memoryBytes.ToString(CultureInfo.InvariantCulture),
                    "--cpu=" + seconds.ToString(CultureInfo.InvariantCulture), "--fsize=1073741824", "--nofile=1024"]);
                // RLIMIT_NPROC counts all threads belonging to the runner user,
                // not only this child; 128 can prevent CoreCLR from creating its
                // startup threads while concurrent build services are present.
                if (cgroup is null) launcherArguments.Add("--nproc=512");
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
            var childArgs = (string[])args.Clone();
            var (outputIndex, batchOutput) = IssuanceOutput(args);
            string? finalOutput = null;
            if (outputIndex >= 0 && args[outputIndex] != "-")
            {
                finalOutput = Path.GetFullPath(args[outputIndex]);
                stagedOutput = Path.Combine(Path.GetDirectoryName(finalOutput)!, ".einvoice-supervised-" + Guid.NewGuid().ToString("N") + ".tmp");
                childArgs[outputIndex] = stagedOutput;
            }
            appArguments.AddRange(childArgs);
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
                "EINVOICE_VALIDATION_WORKER", "EINVOICE_RULE_PUBLIC_KEY_PATH", "EINVOICE_RULE_SIGNATURE_PATH", "EINVOICE_STDIN_TIMEOUT_SECONDS", "EINVOICE_HYBRID_LIMITER", "EINVOICE_IDEMPOTENCY_PATH", "EINVOICE_IDEMPOTENCY_KEY", "EINVOICE_IDEMPOTENCY_MODE", "EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES",
                "EINVOICE_ACTIVATION_SCOPE", "EINVOICE_ACTIVATION_METADATA_PATH", "EINVOICE_ACTIVATION_SIGNATURE_PATH", "EINVOICE_ACTIVATION_KEY_PATH", "EINVOICE_ACTIVATION_STATE_PATH",
                "EINVOICE_HYBRID_DEBUG_DIAGNOSTICS", "EINVOICE_QPDF_PATH", "EINVOICE_VERAPDF_PATH", "EINVOICE_GHOSTSCRIPT_PATH", "EINVOICE_PDFTOTEXT_PATH", "EINVOICE_HYBRID_ICC_PATH", "EINVOICE_HYBRID_FONT_PATH", "EINVOICE_HYBRID_WORK_PATH" })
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
            var child = process;
            async Task PumpInput()
            {
                try { await Console.OpenStandardInput().CopyToAsync(child.StandardInput.BaseStream, deadline.Token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
                finally { try { child.StandardInput.Close(); } catch (Exception ex) when (ex is InvalidOperationException or IOException) { } }
            }
            if (UsesStandardInput(args)) _ = PumpInput();
            else child.StandardInput.Close();
            var largeBatch = (args[0] == "issue-xml-batch" || args[0] == "offline" && args.Length > 4 && args[4] == "issue-xml-batch") && args[^1] == "--large-input";
            var largeInspect = args[0] == "inspect" && args.Length == 3 && args[2] == "--large-input";
            var stdout = ReadBoundedAsync(process.StandardOutput.BaseStream, largeBatch || largeInspect ? 150_000_000 : MaxStdout, deadline.Token);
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
            var stderrText = System.Text.Encoding.UTF8.GetString(stderr.Result);
            parentGuardTriggered = stderrText.Contains("EINVOICE_PARENT_GONE", StringComparison.Ordinal);
            if (process.ExitCode is not (0 or 2 or 3 or 64) && Environment.GetEnvironmentVariable("EINVOICE_CLI_DEBUG_DIAGNOSTICS") == "1")
                debugDiagnostic = stderrText.Length <= 2000 ? stderrText : stderrText[..2000];
            if (process.ExitCode is not (0 or 2 or 3 or 64)) throw new InvalidOperationException("The isolated CLI worker failed.");
            if (stagedOutput is not null)
            {
                if (stdout.Result.Length != 0) throw new InvalidDataException("File issuance unexpectedly wrote to stdout.");
                if (File.Exists(stagedOutput) && (process.ExitCode == 0 || (batchOutput && process.ExitCode is 2 or 3)))
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    File.Move(stagedOutput, finalOutput!, overwrite: true);
                    stagedOutput = null;
                }
                else if (process.ExitCode == 0)
                    throw new InvalidDataException("File issuance did not produce an output.");
            }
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
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = "cli-isolation", message = "The bounded CLI operation could not complete.", failureType = ex.GetType().Name, parentGuardTriggered, debugDiagnostic, workerExitCode = process is not null && started && process.HasExited ? (int?)process.ExitCode : null }));
            return 3;
        }
        finally
        {
            process?.Dispose();
            if (stagedOutput is not null)
                try { File.Delete(stagedOutput); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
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
