// Resolves an operator-protected offline installation into configured runtime assets.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace EInvoice.SDK.Provisioning;

/// <summary>Relative paths within an installed offline asset bundle.</summary>
public sealed record OfflineRuntimeProfile(int SchemaVersion, string RulePackage, string RuleVersion,
    string? Qpdf = null, string? VeraPdf = null, string? Ghostscript = null, string? PdfText = null,
    string? Icc = null, string? Font = null, string? Java = null);

/// <summary>Verified paths for one local runtime configuration. The caller must protect the installation against writers.</summary>
public sealed record OfflineRuntimePaths(string RulePackage, string RuleVersion, string? Qpdf, string? VeraPdf,
    string? Ghostscript, string? PdfText, string? Icc, string? Font, string? JavaHome);

/// <summary>Rechecks installed assets against their local inventory before resolving a named runtime profile.</summary>
public static class OfflineRuntime
{
    private const int MaximumMetadata = 1_000_000;
    private const long MaximumFile = 256_000_000, MaximumTotal = 1_000_000_000;

    /// <summary>Loads a trusted local unsigned package. Use the overload for authenticated rule packages.</summary>
    public static OfflineRuntimePaths Load(string installationRoot, string profilePath) =>
        Load(installationRoot, profilePath, PortableRulePackage.LoadWithIdentity);

    /// <summary>Resolves assets using the caller's trusted package loader, including signature verification when required.</summary>
    public static OfflineRuntimePaths Load(string installationRoot, string profilePath, Func<string, LoadedRulePackage> loadPackage)
    {
        ArgumentNullException.ThrowIfNull(loadPackage);
        if (string.IsNullOrWhiteSpace(installationRoot) || !Path.IsPathFullyQualified(installationRoot))
            throw new ArgumentException("An absolute offline installation directory is required.");
        OfflineAssetInstaller.RequirePath(profilePath);
        var root = Path.GetFullPath(installationRoot);
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Offline installation must be a protected directory, not a link.");
        if (!OperatingSystem.IsWindows())
        {
            var forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(root) & forbidden) != 0) throw new IOException("Offline installation must be private.");
        }
        string Resolve(string relative)
        {
            OfflineAssetInstaller.RequirePath(relative);
            var current = root;
            foreach (var part in relative.Split('/'))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Offline assets must not contain links.");
            }
            return current;
        }
        byte[] Metadata(string relative)
        {
            using var stream = new FileStream(Resolve(relative), FileMode.Open, FileAccess.Read, FileShare.Read);
            return OfflineAssetInstaller.ReadBounded(stream, MaximumMetadata);
        }
        var manifestBytes = Metadata("offline-assets.json");
        using (var json = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { MaxDepth = 8 })) OfflineAssetInstaller.CheckDuplicates(json.RootElement);
        var manifest = JsonSerializer.Deserialize<OfflineAssetManifest>(manifestBytes, OfflineAssetInstaller.Options)
            ?? throw new InvalidDataException("Offline inventory is missing.");
        if (manifest.SchemaVersion != 1 || manifest.Files is null || manifest.Files.Count is 0 or > 5000 ||
            manifest.RulePackages is null || manifest.RulePackages.Count > 32)
            throw new InvalidDataException("Invalid offline inventory.");
        var files = new Dictionary<string, OfflineAssetFile>(StringComparer.OrdinalIgnoreCase);
        var folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[65536];
        long total = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null) throw new InvalidDataException("Missing offline asset.");
            OfflineAssetInstaller.RequirePath(file.Path);
            if (file.Path[0] == '.' || file.Path.Equals("offline-assets.json", StringComparison.OrdinalIgnoreCase) ||
                !folded.Add(file.Path) || !files.TryAdd(file.Path, file) || file.Kind is not ("rule" or "tool" or "data" or "notice") ||
                file.Executable && file.Kind != "tool" || file.Sha256 is null || file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit) ||
                file.Kind != "notice" && (string.IsNullOrWhiteSpace(file.License) || file.License.Length > 256 || string.IsNullOrWhiteSpace(file.Notice)))
                throw new InvalidDataException("Invalid offline asset inventory.");
            using var stream = new FileStream(Resolve(file.Path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 0 || stream.Length > MaximumFile || stream.Length > MaximumTotal - total ||
                file.Kind == "notice" && (stream.Length is 0 or > MaximumMetadata))
                throw new InvalidDataException("Offline asset exceeds its size limit.");
            var length = stream.Length;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long remaining = length;
            while (remaining > 0)
            {
                var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read == 0) throw new InvalidDataException("Offline asset changed during reading.");
                hash.AppendData(buffer, 0, read);
                remaining -= read;
            }
            if (stream.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(file.Sha256)))
                throw new InvalidDataException("Offline asset changed or its digest does not match.");
            if (!OperatingSystem.IsWindows() && file.Executable && (File.GetUnixFileMode(Resolve(file.Path)) & UnixFileMode.UserExecute) == 0)
                throw new InvalidDataException("An offline tool is not executable.");
            total += length;
        }
        foreach (var file in files.Values.Where(x => x.Kind != "notice"))
            if (!files.TryGetValue(file.Notice!, out var notice) || notice.Kind != "notice") throw new InvalidDataException("Offline license notice is missing.");
        if (!files.TryGetValue(profilePath, out var profileFile) || profileFile.Kind != "data")
            throw new InvalidDataException("Runtime profile must be a declared data asset.");
        var profileBytes = Metadata(profileFile.Path);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(profileBytes), Convert.FromHexString(profileFile.Sha256)))
            throw new InvalidDataException("Runtime profile changed during loading.");
        using (var json = JsonDocument.Parse(profileBytes, new JsonDocumentOptions { MaxDepth = 8 })) OfflineAssetInstaller.CheckDuplicates(json.RootElement);
        var profile = JsonSerializer.Deserialize<OfflineRuntimeProfile>(profileBytes, OfflineAssetInstaller.Options)
            ?? throw new InvalidDataException("Runtime profile is missing.");
        if (profile.SchemaVersion != 1 || string.IsNullOrWhiteSpace(profile.RuleVersion) || profile.RuleVersion.Length > 256 ||
            string.IsNullOrWhiteSpace(profile.RulePackage))
            throw new InvalidDataException("Invalid offline runtime profile or rule package.");
        OfflineAssetInstaller.RequirePath(profile.RulePackage);
        var packagePath = manifest.RulePackages.FirstOrDefault(path => string.Equals(path, profile.RulePackage, StringComparison.OrdinalIgnoreCase));
        if (packagePath is null || !files.TryGetValue(packagePath + "/manifest.json", out var ruleManifest) || ruleManifest.Kind != "rule")
            throw new InvalidDataException("Offline rule manifest is missing.");
        var packageRoot = Resolve(packagePath);
        if (loadPackage(packageRoot).Version != profile.RuleVersion)
            throw new InvalidDataException("Offline rule version does not match the installed package.");
        string? Asset(string? path, string kind)
        {
            if (path is null) return null;
            if (!files.TryGetValue(path, out var file) || file.Kind != kind || kind == "tool" && !file.Executable)
                throw new InvalidDataException("Runtime profile references an undeclared or incompatible asset.");
            return Resolve(file.Path);
        }
        var java = Asset(profile.Java, "tool");
        string? javaHome = null;
        if (java is not null)
        {
            var bin = Path.GetDirectoryName(java);
            if (bin is null || !string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFileName(java), OperatingSystem.IsWindows() ? "java.exe" : "java", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Java must identify the runtime's bin/java executable.");
            javaHome = Path.GetDirectoryName(bin) ?? throw new InvalidDataException("Invalid Java runtime path.");
        }
        return new(packageRoot, profile.RuleVersion, Asset(profile.Qpdf, "tool"), Asset(profile.VeraPdf, "tool"),
            Asset(profile.Ghostscript, "tool"), Asset(profile.PdfText, "tool"), Asset(profile.Icc, "data"), Asset(profile.Font, "data"), javaHome);
    }
}
