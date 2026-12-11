// Installs an independently pinned offline asset bundle without network access.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.Validation;

namespace EInvoice.SDK.Provisioning;

public sealed record OfflineAssetFile(string Path, string Sha256, string Kind, string? License, string? Notice, bool Executable = false);
public sealed record OfflineAssetManifest(int SchemaVersion, IReadOnlyList<OfflineAssetFile> Files, IReadOnlyList<string> RulePackages);
public sealed record OfflineAssetInstallResult(string Destination, int FileCount, IReadOnlyList<string> RulePackages);

/// <summary>
/// Installs a hash-pinned operator-supplied bundle into a new private directory.
/// The digest authenticates only against the independently trusted expected value; it does not grant redistribution rights.
/// </summary>
public static class OfflineAssetInstaller
{
    private const long MaximumArchive = 1_000_000_000, MaximumTotal = 1_000_000_000, MaximumFile = 256_000_000;
    private const int MaximumManifest = 1_000_000;
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    public static OfflineAssetInstallResult Install(string archivePath, string expectedSha256, string destination)
    {
        if (!Path.IsPathFullyQualified(archivePath) || !Path.IsPathFullyQualified(destination)) throw new ArgumentException("Absolute archive and destination paths are required.");
        if (expectedSha256 is null || expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit)) throw new ArgumentException("An independently trusted SHA-256 digest is required.");
        var target = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(target) ?? throw new ArgumentException("A destination parent is required.");
        if (!Directory.Exists(parent) || (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0 || Directory.Exists(target) || File.Exists(target))
            throw new IOException("Destination parent must exist and destination must be new.");
        if (!OperatingSystem.IsWindows())
        {
            var forbidden = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((File.GetUnixFileMode(parent) & forbidden) != 0) throw new IOException("The destination parent must be private.");
        }
        var stage = Path.Combine(parent, ".einvoice-offline-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(stage);
        else Directory.CreateDirectory(stage, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var snapshot = Path.Combine(stage, ".source.zip");
            using (var source = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = CreatePrivate(snapshot))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[65536];
                long bytes = 0;
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
                {
                    bytes += read;
                    if (bytes > MaximumArchive) throw new InvalidDataException("Offline archive exceeds the byte limit.");
                    hash.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                }
                output.Flush(flushToDisk: true);
                if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(expectedSha256)))
                    throw new InvalidDataException("Offline archive digest does not match.");
            }
            OfflineAssetManifest manifest;
            using (var zip = ZipFile.OpenRead(snapshot))
            {
                if (zip.Entries.Count is 0 or > 5001) throw new InvalidDataException("Invalid offline archive entry count.");
                var index = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    var directoryEntry = entry.FullName.EndsWith('/');
                    var name = directoryEntry ? entry.FullName[..^1] : entry.FullName;
                    RequirePath(name);
                    var fileType = (entry.ExternalAttributes >> 16) & 0xF000;
                    if (fileType is not (0 or 0x8000 or 0x4000) || directoryEntry && fileType == 0x8000 || !directoryEntry && fileType == 0x4000)
                        throw new InvalidDataException("Links and special archive entries are not accepted.");
                    if (!directoryEntry && !index.TryAdd(name, entry)) throw new InvalidDataException("Duplicate offline archive path.");
                }
                if (!index.TryGetValue("offline-assets.json", out var descriptor) || descriptor.Length > MaximumManifest)
                    throw new InvalidDataException("Offline asset manifest is missing or too large.");
                byte[] descriptorBytes;
                using (var input = descriptor.Open()) descriptorBytes = ReadBounded(input, MaximumManifest);
                using (var json = JsonDocument.Parse(descriptorBytes, new JsonDocumentOptions { MaxDepth = 8 })) CheckDuplicates(json.RootElement);
                manifest = JsonSerializer.Deserialize<OfflineAssetManifest>(descriptorBytes, Options) ?? throw new InvalidDataException("Missing offline asset manifest.");
                if (manifest.SchemaVersion != 1 || manifest.Files is null || manifest.Files.Count is 0 or > 5000 || manifest.RulePackages is null || manifest.RulePackages.Count > 32)
                    throw new InvalidDataException("Invalid offline asset manifest.");
                var files = new Dictionary<string, OfflineAssetFile>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in manifest.Files)
                {
                    if (file is null) throw new InvalidDataException("Missing offline asset entry.");
                    RequirePath(file.Path);
                    if (file.Path.Equals("offline-assets.json", StringComparison.OrdinalIgnoreCase) || file.Path[0] == '.' ||
                        file.Sha256 is null || file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit) || file.Kind is not ("rule" or "tool" or "data" or "notice") ||
                        file.Executable && file.Kind != "tool" || !files.TryAdd(file.Path, file))
                        throw new InvalidDataException("Invalid offline asset entry.");
                    if (file.Kind != "notice" && (string.IsNullOrWhiteSpace(file.License) || file.License.Length > 256 || string.IsNullOrWhiteSpace(file.Notice)))
                        throw new InvalidDataException("Every asset requires a license and notice reference.");
                }
                foreach (var file in files.Values.Where(x => x.Kind != "notice"))
                    if (!files.TryGetValue(file.Notice!, out var notice) || notice.Kind != "notice")
                        throw new InvalidDataException("An asset license notice is missing.");
                if (index.Count != files.Count + 1 || files.Keys.Any(name => !index.ContainsKey(name)))
                    throw new InvalidDataException("Archive files do not match the manifest.");
                long total = 0;
                foreach (var file in files.Values)
                {
                    var entry = index[file.Path];
                    if (entry.Length < 0 || entry.Length > MaximumFile || entry.Length > MaximumTotal - total)
                        throw new InvalidDataException("Offline asset exceeds the byte limit.");
                    var outputPath = Path.Combine(stage, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    using var input = entry.Open();
                    using var output = CreatePrivate(outputPath);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[65536];
                    long size = 0;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        size += read;
                        if (size > entry.Length || size > MaximumFile || size > MaximumTotal - total) throw new InvalidDataException("Offline asset exceeds the declared length.");
                        hash.AppendData(buffer, 0, read);
                        output.Write(buffer, 0, read);
                    }
                    if (size != entry.Length || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(file.Sha256)))
                        throw new InvalidDataException("Offline asset digest or size does not match.");
                    if (file.Kind == "notice" && (size is 0 or > MaximumManifest))
                        throw new InvalidDataException("License notice is empty or too large.");
                    output.Flush(flushToDisk: true);
                    if (!OperatingSystem.IsWindows() && file.Executable)
                        File.SetUnixFileMode(outputPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    total += size;
                }
                var packageNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var package in manifest.RulePackages)
                {
                    RequirePath(package);
                    if (!packageNames.Add(package) || !files.TryGetValue(package + "/manifest.json", out var packageManifest) || packageManifest.Kind != "rule")
                        throw new InvalidDataException("Invalid offline rule package registration.");
                    _ = PortableRulePackage.Load(Path.Combine(stage, package.Replace('/', Path.DirectorySeparatorChar)));
                }
                using var writtenManifest = CreatePrivate(Path.Combine(stage, "offline-assets.json"));
                writtenManifest.Write(descriptorBytes);
                writtenManifest.Flush(flushToDisk: true);
            }
            File.Delete(snapshot);
            Directory.Move(stage, target);
            return new(target, manifest.Files.Count, manifest.RulePackages.ToArray());
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
    }

    private static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }
    internal static byte[] ReadBounded(Stream input, int maximum)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + read > maximum) throw new InvalidDataException("Offline metadata exceeds the byte limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
    internal static void RequirePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1024 || path[0] == '/' || path.Contains('\\') || path.Contains(':') ||
            path.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => char.IsControl(c) || c is '<' or '>' or '"' or '|' or '?' or '*') || IsWindowsDeviceName(part)))
            throw new InvalidDataException("Unsafe offline asset path.");
    }
    private static bool IsWindowsDeviceName(string name)
    {
        var stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9';
    }
    internal static void CheckDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate offline manifest property.");
                CheckDuplicates(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CheckDuplicates(item);
    }
}
