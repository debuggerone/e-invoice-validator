// Runs validation in an isolated worker process with resource limits.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace EInvoice.Validation;

/// <summary>Trusted host configuration for a separate validation worker.</summary>
public sealed record ValidationWorkerOptions(string Executable, IReadOnlyList<string> Arguments,
 TimeSpan Timeout, long MaxWorkingSetBytes, long MaxManagedHeapBytes, string? LinuxCgroupRoot = null,
 int MaxConcurrency = 4, int MaxQueued = 16, int LinuxMaxProcesses = 32, int LinuxCpuQuotaPercent = 100,
 string? LinuxBubblewrap = null, string? LinuxWorkerRoot = null,
 bool WindowsJobLimits = false, int WindowsCpuSeconds = 30, int WindowsMaxProcesses = 32)
{
    /// <summary>Maximum XML input size and character count for this worker.</summary>
    public XmlInputLimits InputLimits { get; init; } = new();
    /// <summary>Precompile verified rules in each worker before its validation.</summary>
    public bool PrewarmRules { get; init; }
    /// <summary>Host-provisioned French artifact paths relative to the signed package root and their trusted descriptor hashes.</summary>
    public FrenchWorkerArtifacts? FrenchArtifacts { get; init; }
    public string? ExpectedFrenchAssemblyId { get; init; }
    internal bool ExplainAmounts { get; init; }
    internal string? FrenchOperation { get; init; }
    internal string? FrenchContext { get; init; }

    /// <summary>When set, the worker must validate with this exact SHA-256 manifest identity.</summary>
    public string? ExpectedManifestSha256 { get; init; }
    /// <summary>When set, the worker must confirm the requested validation engine identity.</summary>
    public string? ExpectedEngineIdentity { get; init; }

    /// <summary>Trusted AppContainer supervisor and pre-provisioned package SID. Both require Windows job limits.</summary>
    /// <summary>Externally trusted RSA SubjectPublicKeyInfo and detached signature, encoded as base64.</summary>
    public string? RuleTrustPublicKey
    {
        get; init;
    }
    public string? RuleTrustSignature
    {
        get; init;
    }
    public string? WindowsAppContainerLauncher
    {
        get; init;
    }
    public string? WindowsAppContainerSid
    {
        get; init;
    }
    public string? WindowsAppContainerWorkingDirectory
    {
        get; init;
    }
    public string? WindowsAppContainerDotnetRoot
    {
        get; init;
    }
    // Preserve the v0.1.1 metadata signatures for previously compiled callers.
    public ValidationWorkerOptions(string Executable, IReadOnlyList<string> Arguments,
     TimeSpan Timeout, long MaxWorkingSetBytes, long MaxManagedHeapBytes, string? LinuxCgroupRoot)
     : this(Executable, Arguments, Timeout, MaxWorkingSetBytes, MaxManagedHeapBytes, LinuxCgroupRoot,
      4, 16, 32, 100, null, null, false, 30, 32)
    {
    }

    public void Deconstruct(out string Executable, out IReadOnlyList<string> Arguments,
     out TimeSpan Timeout, out long MaxWorkingSetBytes, out long MaxManagedHeapBytes, out string? LinuxCgroupRoot)
    {
        Executable = this.Executable;
        Arguments = this.Arguments;
        Timeout = this.Timeout;
        MaxWorkingSetBytes = this.MaxWorkingSetBytes;
        MaxManagedHeapBytes = this.MaxManagedHeapBytes;
        LinuxCgroupRoot = this.LinuxCgroupRoot;
    }
}

/// <summary>Host-provisioned artifact descriptors and trusted SHA-256 identities.</summary>
public sealed record FrenchWorkerArtifacts(string? CdarSchemaDirectory, string? CdarSchemaSha256, string? ReportingSchemaDirectory, string? ReportingSchemaSha256, string? CodeListPath, string? CodeListSha256);

/// <summary>Worker protocol metadata; the XML bytes follow as a separate framed payload.</summary>
public sealed record ValidationWorkerRequest(string PackageRoot, string Version, int XmlLength)
{
    /// <summary>Optional worker input limits; omitted requests use the historical defaults.</summary>
    public XmlInputLimits? InputLimits { get; init; }
    public bool ExplainAmounts { get; init; }
    public string? FrenchOperation { get; init; }
    public string? FrenchContext { get; init; }
    public FrenchWorkerArtifacts? FrenchArtifacts { get; init; }
    public string? ExpectedFrenchAssemblyId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpectedManifestSha256 { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpectedEngineIdentity { get; init; }
}
public sealed record ValidationWorkerResponse(Result? Result, string? Error)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ManifestSha256 { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EngineIdentity { get; init; }
}

/// <summary>Identifies validation assemblies and runtime environment used by this process.</summary>
public static class ValidationEngineIdentity
{
    public static string Current
    {
        get
        {
            var material = string.Join("\n", typeof(ProfileRuleRegistry).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                typeof(Issue).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                typeof(Validator).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                typeof(SaxonSchematron).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                typeof(Saxon.Api.Processor).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "other",
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString());
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
        }
    }
}

/// <summary>One-time, host-provisioned AppContainer identity and private ACL root for a single job.</summary>
public sealed record WindowsAppContainerJob(string Sid, string ScratchRoot);

/// <summary>
/// Runs a portable rules package in a child process with a timeout, managed heap cap,
/// bounded IPC and working-set monitoring. A delegated Linux cgroup v2 root provides
/// a hard memory limit. The worker executable and rule package must be trusted
/// application configuration. This is not a filesystem or network sandbox.
/// </summary>
public sealed class IsolatedValidator
{
    private static readonly System.Diagnostics.ActivitySource Timing = new("EInvoice.Validation.Runtime");
    private const int MaxMetadata = 16_384, MaxOutput = 8_000_000, MaxError = 1_000_000;
    private readonly ValidationWorkerOptions options;
    /// <summary>Input limits enforced by this isolated worker.</summary>
    public XmlInputLimits InputLimits => options.InputLimits;
    private readonly SemaphoreSlim slots;
    private static readonly HashSet<string> claimedWindowsSids = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> claimedWindowsRoots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object claimedWindowsSidsLock = new();
    private int waiting;
    public IsolatedValidator(ValidationWorkerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.InputLimits);
        options.InputLimits.Validate();
        if (string.IsNullOrWhiteSpace(options.Executable) || options.Arguments is null || options.Arguments.Any(x => x is null) ||
           options.Timeout <= TimeSpan.Zero || options.Timeout > TimeSpan.FromHours(1) ||
           options.MaxWorkingSetBytes < 64_000_000 || options.MaxManagedHeapBytes < 32_000_000 || options.MaxManagedHeapBytes > options.MaxWorkingSetBytes ||
           options.LinuxCgroupRoot is not null && (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(options.LinuxCgroupRoot)) ||
           options.MaxConcurrency is < 1 or > 128 || options.MaxQueued is < 0 or > 10000 ||
           options.LinuxMaxProcesses is < 1 or > 4096 || options.LinuxCpuQuotaPercent is < 1 or > 10000 ||
           (options.RuleTrustPublicKey is null) != (options.RuleTrustSignature is null) ||
           options.ExpectedManifestSha256 is not null && (options.ExpectedManifestSha256.Length != 64 || options.ExpectedManifestSha256.Any(c => !char.IsAsciiHexDigit(c))) ||
           options.ExpectedEngineIdentity is { Length: > 128 } || options.ExpectedEngineIdentity == "" ||
           options.RuleTrustPublicKey is not null && (options.RuleTrustPublicKey.Length is 0 or > 11000 || options.RuleTrustSignature!.Length is 0 or > 11000) ||
           options.WindowsCpuSeconds is < 1 or > 3600 || options.WindowsMaxProcesses is < 1 or > 4096 ||
           options.WindowsJobLimits && (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(options.Executable)) ||
           (options.WindowsAppContainerLauncher is null) != (options.WindowsAppContainerSid is null) ||
           (options.WindowsAppContainerLauncher is null) != (options.WindowsAppContainerWorkingDirectory is null) ||
           options.WindowsAppContainerLauncher is not null && (!OperatingSystem.IsWindows() || !options.WindowsJobLimits ||
            !Path.IsPathFullyQualified(options.WindowsAppContainerLauncher) || !Path.IsPathFullyQualified(options.WindowsAppContainerWorkingDirectory!) ||
            !options.WindowsAppContainerSid!.StartsWith("S-1-15-2-", StringComparison.Ordinal)) ||
           options.WindowsAppContainerDotnetRoot is not null && (options.WindowsAppContainerLauncher is null || !Path.IsPathFullyQualified(options.WindowsAppContainerDotnetRoot)) ||
           (options.LinuxBubblewrap is null) != (options.LinuxWorkerRoot is null) ||
           options.LinuxBubblewrap is not null && (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(options.LinuxBubblewrap) ||
             !Path.IsPathFullyQualified(options.LinuxWorkerRoot!) || Path.GetFullPath(options.LinuxWorkerRoot!) == Path.GetPathRoot(options.LinuxWorkerRoot!) ||
             !Path.IsPathFullyQualified(options.Executable)))
            throw new ArgumentException("Invalid validation worker limits", nameof(options));
        this.options = options with
        {
            Arguments = Array.AsReadOnly(options.Arguments.ToArray())
        };
        slots = new SemaphoreSlim(options.MaxConcurrency, options.MaxConcurrency);
    }

    public Task<Result> ValidateWithCalculationsAsync(byte[] xml, string packageRoot, string version, CancellationToken cancellationToken = default) =>
        ValidateCoreAsync(xml, packageRoot, version, options with { ExplainAmounts = true }, cancellationToken);

    public Task<Result> ValidateAsync(byte[] xml, string packageRoot, string version, CancellationToken cancellationToken = default) =>
     ValidateCoreAsync(xml, packageRoot, version, options, cancellationToken);

    /// <summary>Runs a French composite in the same bounded worker supervisor. Context is bounded JSON; artifacts come only from host configuration.</summary>
    public Task<Result> ValidateFrenchAsync(byte[] xml, string packageRoot, string version, string operation, string contextJson, CancellationToken cancellationToken = default)
    {
        if (operation is not ("invoice" or "cdar" or "transaction-reporting" or "payment-reporting") || contextJson is null || System.Text.Encoding.UTF8.GetByteCount(contextJson) > 8192)
            throw new ArgumentException("Invalid French worker operation or context.");
        return ValidateCoreAsync(xml, packageRoot, version, options with { FrenchOperation = operation, FrenchContext = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(contextJson)) }, cancellationToken);
    }

    /// <summary>Runs within the same admission limits and requires the worker to confirm its rules and engine.</summary>
    public Task<Result> ValidateWithExpectedContextAsync(byte[] xml, string packageRoot, string version,
        string manifestSha256, string engineIdentity, CancellationToken cancellationToken = default)
    {
        if (manifestSha256 is null || manifestSha256.Length != 64 || manifestSha256.Any(c => !char.IsAsciiHexDigit(c)) ||
            string.IsNullOrEmpty(engineIdentity) || engineIdentity.Length > 128)
            throw new ArgumentException("Invalid expected validation context.");
        return ValidateCoreAsync(xml, packageRoot, version, options with
        { ExpectedManifestSha256 = manifestSha256, ExpectedEngineIdentity = engineIdentity }, cancellationToken);
    }

    /// <summary>Run one job using a distinct host-provisioned profile and private ACL root.
    /// The host must create a fresh profile and exclusive root, grant runtime and rule access,
    /// and retire both even after process or host failure. SIDs cannot be reused in this process.</summary>
    public Task<Result> ValidateWithAppContainerJobAsync(byte[] xml, string packageRoot, string version, WindowsAppContainerJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (options.WindowsAppContainerLauncher is null || !options.WindowsJobLimits || !OperatingSystem.IsWindows() ||
         string.IsNullOrWhiteSpace(job.Sid) || !job.Sid.StartsWith("S-1-15-2-", StringComparison.Ordinal) ||
         string.IsNullOrWhiteSpace(job.ScratchRoot) || !Path.IsPathFullyQualified(job.ScratchRoot))
            throw new ArgumentException("Invalid per-job AppContainer identity", nameof(job));
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > options.InputLimits.MaxBytes) return Task.FromResult(Failure("XML input exceeds byte limit"));
        var canonicalSid = new System.Security.Principal.SecurityIdentifier(job.Sid).Value;
        if (!canonicalSid.StartsWith("S-1-15-2-", StringComparison.Ordinal))
            throw new ArgumentException("Expected an AppContainer SID", nameof(job));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(job.ScratchRoot));
        if (root == Path.GetPathRoot(root) || !Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            return Task.FromResult(Failure("AppContainer job scratch root is unavailable or is a reparse point"));
        lock (claimedWindowsSidsLock)
        {
            if (claimedWindowsSids.Count >= 100_000 || claimedWindowsSids.Contains(canonicalSid) || claimedWindowsRoots.Any(previous =>
             string.Equals(previous, root, StringComparison.OrdinalIgnoreCase) ||
             previous.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
             root.StartsWith(previous + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(Failure("AppContainer job identity or scratch root has already been used, or the identity limit was reached"));
            claimedWindowsSids.Add(canonicalSid);
            claimedWindowsRoots.Add(root);
        }
        var jobOptions = options with
        {
            WindowsAppContainerSid = canonicalSid,
            WindowsAppContainerWorkingDirectory = root
        };
        return ValidateCoreAsync(xml, packageRoot, version, jobOptions, cancellationToken);
    }

    private async Task<Result> ValidateCoreAsync(byte[] xml, string packageRoot, string version, ValidationWorkerOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(xml);
        cancellationToken.ThrowIfCancellationRequested();
        if (xml.Length > options.InputLimits.MaxBytes) return Failure("XML input exceeds byte limit");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(options.Timeout);
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (!slots.Wait(0))
            {
                if (Interlocked.Increment(ref waiting) > options.MaxQueued)
                {
                    Interlocked.Decrement(ref waiting);
                    return Failure("Validation worker queue is full");
                }
                try
                {
                    await slots.WaitAsync(deadline.Token);
                }
                finally { Interlocked.Decrement(ref waiting); }
            }
            try
            {
                return await ValidateWorkerAsync(xml, packageRoot, version, options, deadline.Token);
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Failure("Validation worker exceeded time limit"); }
    }

    private async Task<Result> ValidateWorkerAsync(byte[] xml, string packageRoot, string version, ValidationWorkerOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (options.LinuxBubblewrap is not null && Path.GetFullPath(packageRoot) == Path.GetPathRoot(Path.GetFullPath(packageRoot)))
            return Failure("Validation package root cannot be the filesystem root");
        if (xml.Length > options.InputLimits.MaxBytes)
            return Failure("XML input exceeds byte limit");
        var metadata = JsonSerializer.SerializeToUtf8Bytes(new ValidationWorkerRequest(Path.GetFullPath(packageRoot), version, xml.Length)
        { ExplainAmounts = options.ExplainAmounts, InputLimits = options.InputLimits, ExpectedManifestSha256 = options.ExpectedManifestSha256, ExpectedEngineIdentity = options.ExpectedEngineIdentity, FrenchOperation = options.FrenchOperation, FrenchContext = options.FrenchContext, FrenchArtifacts = options.FrenchArtifacts, ExpectedFrenchAssemblyId = options.ExpectedFrenchAssemblyId });
        if (metadata.Length > MaxMetadata)
            return Failure("Worker request metadata exceeds limit");
        var cgroup = options.LinuxCgroupRoot is null ? null : Path.Combine(options.LinuxCgroupRoot, "einvoice-" + Guid.NewGuid().ToString("N"));
        var jobScratch = options.WindowsAppContainerWorkingDirectory is null ? null : Path.Combine(options.WindowsAppContainerWorkingDirectory, "einvoice-" + Guid.NewGuid().ToString("N"));
        var start = new ProcessStartInfo(cgroup is null ? options.WindowsAppContainerLauncher ?? options.LinuxBubblewrap ?? options.Executable : "/bin/sh") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        if (options.WindowsAppContainerLauncher is not null)
        {
            start.ArgumentList.Add(options.WindowsAppContainerSid!);
            start.ArgumentList.Add(jobScratch!);
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(options.Executable);
        }
        if (cgroup is not null)
        {
            // The trusted shell joins before exec, so neither the runtime nor bubblewrap
            // can start outside the configured cgroup. The shell's own startup is outside.
            foreach (var argument in new[] { "-c", "printf '%s' \"$$\" > \"$1/cgroup.procs\" || exit 125; shift; exec \"$@\"", "einvoice-cgroup", cgroup, options.LinuxBubblewrap ?? options.Executable })
                start.ArgumentList.Add(argument);
        }
        if (options.LinuxBubblewrap is not null)
        {
            // bubblewrap failure is fatal; do not retry without the sandbox.
            foreach (var argument in new[]{"--die-with-parent","--unshare-all","--new-session","--proc","/proc","--dev","/dev","--tmpfs","/tmp",
    "--ro-bind","/usr","/usr","--ro-bind-try","/lib","/lib","--ro-bind-try","/lib64","/lib64",
    "--ro-bind-try","/bin","/bin","--ro-bind",options.LinuxWorkerRoot!,options.LinuxWorkerRoot!,
    "--ro-bind",Path.GetFullPath(packageRoot),Path.GetFullPath(packageRoot),"--chdir","/tmp","--",options.Executable})
                start.ArgumentList.Add(argument);
        }
        foreach (var argument in options.Arguments)
            start.ArgumentList.Add(argument);
        // Avoid inheriting application credentials and runtime injection settings.
        // An absolute executable is recommended; the platform supplies executable lookup.
        start.Environment.Clear();
        // A framework-dependent worker must use the same trusted runtime installation
        // as its parent when the shared issuance context binds the runtime identity.
        // Derive it from the loaded runtime, not from inherited environment variables.
        if (options.ExpectedEngineIdentity is not null && options.LinuxBubblewrap is null && options.WindowsAppContainerLauncher is null)
        {
            var runtimeDirectory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
            var runtimeRoot = Directory.GetParent(runtimeDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.Parent?.Parent?.FullName;
            if (runtimeRoot is not null && Path.IsPathFullyQualified(runtimeRoot) && Directory.Exists(Path.Combine(runtimeRoot, "host", "fxr")))
                start.Environment["DOTNET_ROOT"] = runtimeRoot;
        }
        if (Environment.GetEnvironmentVariable("EINVOICE_HYBRID_DEBUG_DIAGNOSTICS") == "1")
            start.Environment["EINVOICE_WORKER_DEBUG_DIAGNOSTICS"] = "1";
        if (options.PrewarmRules)
            start.Environment["EINVOICE_PREWARM_RULES"] = "true";
        if (options.RuleTrustPublicKey is not null)
        {
            start.Environment["EINVOICE_WORKER_RULE_TRUST_REQUIRED"] = "true";
            start.Environment["EINVOICE_WORKER_RULE_PUBLIC_KEY"] = options.RuleTrustPublicKey;
            start.Environment["EINVOICE_WORKER_RULE_SIGNATURE"] = options.RuleTrustSignature!;
        }
        if (options.WindowsAppContainerLauncher is not null)
        {
            // AppContainer profile resolution uses the calling account's local profile.
            // Supply only OS paths, never the application's inherited environment.
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!Path.IsPathFullyQualified(localAppData) || !Path.IsPathFullyQualified(systemRoot))
                return Failure("Windows AppContainer host profile paths are unavailable");
            start.Environment["LOCALAPPDATA"] = localAppData;
            start.Environment["SystemRoot"] = systemRoot;
            start.Environment["TEMP"] = jobScratch!;
            start.Environment["TMP"] = jobScratch!;
            start.Environment["EINVOICE_WORKER_SCRATCH"] = jobScratch!;
            if (options.WindowsAppContainerDotnetRoot is not null)
                start.Environment["DOTNET_ROOT"] = options.WindowsAppContainerDotnetRoot;
        }
        // The CLR value is hexadecimal. Remove per-heap overrides so the aggregate cap applies.
        foreach (var suffix in new[] { "LOH", "POH", "SOH", "LOHPercent", "POHPercent", "SOHPercent" })
        {
            start.Environment.Remove("DOTNET_GCHeapHardLimit" + suffix);
            start.Environment.Remove("COMPlus_GCHeapHardLimit" + suffix);
        }
        start.Environment.Remove("COMPlus_GCHeapHardLimit");
        start.Environment["DOTNET_GCHeapHardLimit"] = options.MaxManagedHeapBytes.ToString("X", CultureInfo.InvariantCulture);
        using var process = new Process { StartInfo = start };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(options.Timeout);
        int memoryExceeded = 0;
        Microsoft.Win32.SafeHandles.SafeFileHandle? windowsJob = null;
        void Kill()
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (jobScratch is not null)
            {
                // The operator provisions the root and inheritable ACLs in advance.
                if (!Directory.Exists(options.WindowsAppContainerWorkingDirectory!))
                    return Failure("Windows AppContainer scratch root is unavailable");
                Directory.CreateDirectory(jobScratch);
            }
            if (options.WindowsJobLimits)
                windowsJob = WindowsWorkerJob.Create(options.MaxWorkingSetBytes, options.WindowsCpuSeconds, options.WindowsMaxProcesses);
            if (cgroup is not null)
            {
                // The parent must receive a delegated cgroup v2 directory with the required controllers.
                Directory.CreateDirectory(cgroup);
                File.WriteAllText(Path.Combine(cgroup, "memory.max"), options.MaxWorkingSetBytes.ToString(CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(cgroup, "memory.swap.max"), "0");
                File.WriteAllText(Path.Combine(cgroup, "pids.max"), options.LinuxMaxProcesses.ToString(CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(cgroup, "cpu.max"), $"{options.LinuxCpuQuotaPercent * 1000} 100000");
            }
            using var measuredStage = Timing.StartActivity("worker.launch");
            if (!process.Start())
                return Failure("Validation worker failed to start");
            measuredStage?.Stop();
            if (windowsJob is not null)
                WindowsWorkerJob.Assign(windowsJob, process.Handle);
            async Task WriteRequest()
            {
                var header = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(header, metadata.Length);
                await process.StandardInput.BaseStream.WriteAsync(header, limit.Token);
                await process.StandardInput.BaseStream.WriteAsync(metadata, limit.Token);
                await process.StandardInput.BaseStream.WriteAsync(xml, limit.Token);
                await process.StandardInput.BaseStream.FlushAsync(limit.Token);
                process.StandardInput.Close();
            }
            async Task<byte[]> ReadBounded(Stream stream, int maximum)
            {
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                while (true)
                {
                    int count = await stream.ReadAsync(buffer, limit.Token);
                    if (count == 0)
                        break;
                    if (output.Length + count > maximum)
                    {
                        Kill();
                        throw new InvalidDataException("Worker output exceeds limit");
                    }
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
            async Task Monitor()
            {
                while (!process.HasExited)
                {
                    try
                    {
                        process.Refresh();
                        if (process.WorkingSet64 > options.MaxWorkingSetBytes)
                        {
                            Interlocked.Exchange(ref memoryExceeded, 1);
                            Kill();
                            return;
                        }
                    }
                    catch (InvalidOperationException) when (process.HasExited) { return; }
                    await Task.Delay(25, limit.Token);
                }
            }
            var input = WriteRequest();
            var stdout = ReadBounded(process.StandardOutput.BaseStream, MaxOutput);
            var stderr = ReadBounded(process.StandardError.BaseStream, MaxError);
            var exit = process.WaitForExitAsync(limit.Token);
            var monitor = Monitor();
            await Task.WhenAll(input, stdout, stderr, exit, monitor);
            if (Volatile.Read(ref memoryExceeded) != 0)
                return Failure("Validation worker exceeded memory limit");
            if (process.ExitCode != 0)
            {
                if (Environment.GetEnvironmentVariable("EINVOICE_HYBRID_DEBUG_DIAGNOSTICS") == "1")
                {
                    var detail = await stderr;
                    Console.Error.WriteLine($"Validation worker exit {process.ExitCode}: {System.Text.Encoding.UTF8.GetString(detail.AsSpan(0, Math.Min(detail.Length, 2000)))}");
                }
                return Failure("Validation worker failed");
            }
            var reply = JsonSerializer.Deserialize<ValidationWorkerResponse>(await stdout);
            if (reply?.Result is null || reply.Error is not null)
                return Failure("Validation worker returned an incomplete response");
            if (options.ExpectedManifestSha256 is not null &&
                !string.Equals(options.ExpectedManifestSha256, reply.ManifestSha256, StringComparison.OrdinalIgnoreCase))
                return Failure("Validation worker did not confirm the expected rule manifest");
            if (options.ExpectedEngineIdentity is not null && reply.EngineIdentity != options.ExpectedEngineIdentity)
                return Failure("Validation worker did not confirm the expected engine identity");
            return reply.Result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Failure("Validation worker exceeded time limit"); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            return Failure(Volatile.Read(ref memoryExceeded) != 0 ? "Validation worker exceeded memory limit" : "Validation worker failed");
        }
        finally
        {
            Kill();
            windowsJob?.Dispose();
            if (jobScratch is not null)
            {
                try
                {
                    if (!process.HasExited)
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch (Exception e) when (e is InvalidOperationException or TimeoutException) { }
                try
                {
                    Directory.Delete(jobScratch, true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (cgroup is not null)
            {
                // Kill descendants even if the original worker has already exited or
                // reparented them. This is best effort; a supervisor must reap stale
                // groups if the host itself crashes.
                try
                {
                    File.WriteAllText(Path.Combine(cgroup, "cgroup.kill"), "1");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                try
                {
                    if (!process.HasExited)
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch (Exception e) when (e is InvalidOperationException or TimeoutException) { }
                try
                {
                    Directory.Delete(cgroup);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
    private static Result Failure(string message) => new([new Issue("isolation", "error", message)], false);
}
