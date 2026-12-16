// An operator-protected offline cache. Signed server activation uses RuleActivationManager separately.
using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace EInvoice.SDK.Provisioning;

public sealed record CachedBundle(string ArchiveSha256, string[] Profiles, string[] ManifestHashes);
public sealed record CachedProfile(string Location, LoadedRulePackage Package);

public sealed class RuleCache
{
    private readonly string root;
    private readonly Func<string, LoadedRulePackage> load;
    private string History => Path.Combine(root, "rules.lock.json");

    public RuleCache(string directory, Func<string, LoadedRulePackage> loader)
    {
        load = loader ?? throw new ArgumentNullException(nameof(loader));
        root = Path.GetFullPath(directory);
        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(root);
        else Directory.CreateDirectory(root, owner);
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint) ||
            (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(root) & ~owner) != 0))
            throw new IOException("Use a private cache directory.");
    }

    private List<CachedBundle> Read() => !File.Exists(History) ? [] :
        JsonSerializer.Deserialize<List<CachedBundle>>(File.ReadAllBytes(History)) ??
            throw new InvalidDataException("Invalid rule lock file.");

    private void Publish(List<CachedBundle> history)
    {
        var temp = History + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, history);
                output.Flush(true);
            }
            File.Move(temp, History, true);
        }
        finally { File.Delete(temp); }
    }

    private static string Digest(string digest) => digest.Length == 64 && digest.All(Uri.IsHexDigit)
        ? digest.ToLowerInvariant() : throw new InvalidDataException("Supply an independently verified SHA-256.");

    private List<CachedProfile> Open(CachedBundle bundle)
    {
        var directory = Path.Combine(root, Digest(bundle.ArchiveSha256));
        var result = new List<CachedProfile>();
        foreach (var profile in bundle.Profiles)
        {
            LoadedRulePackage? verified = null;
            var paths = OfflineRuntime.Load(directory, profile, path => verified = load(path));
            result.Add(new(paths.RulePackage, verified ?? throw new InvalidDataException("Rule verification failed.")));
        }
        if (result.Count == 0 || !result.Select(x => x.Package.ManifestSha256).SequenceEqual(bundle.ManifestHashes))
            throw new InvalidDataException("The locked rules have changed.");
        return result;
    }

    public IReadOnlyList<CachedProfile> Current() => Open(Read().LastOrDefault() ??
        throw new InvalidDataException("No active rule bundle. Install the required licensed assets with setup."));

    public CachedProfile Resolve(byte[] xml, string? version = null)
    {
        var identity = ProfileDetection.Detect(xml).Identity ?? throw new InvalidDataException("Unknown invoice profile.");
        var matches = Current().Where(p => (version == null || version == p.Package.Version) &&
            new EInvoiceSdk(p.Package.Registry).AvailableProfileRegistrations.Any(r =>
                r.Identity.Syntax == identity.Syntax && r.Identity.SpecificationId == identity.SpecificationId &&
                (r.IgnoreProcessId || r.Identity.ProcessId == identity.ProcessId) && r.Version == p.Package.Version))
            .DistinctBy(x => x.Package.ManifestSha256).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidDataException("Missing compatible licensed assets for this syntax, profile, process and version."),
            _ => throw new InvalidDataException("Ambiguous rule selection. Pin a version or select a narrower runtime profile.")
        };
    }

    public async Task<CachedBundle> InstallAsync(string source, string sha256, string[] profiles, bool update,
        CancellationToken cancellation = default)
    {
        var digest = Digest(sha256);
        if (profiles.Length is < 1 or > 32) throw new ArgumentException("Supply one to 32 runtime profiles.");
        using var writer = File.Open(Path.Combine(root, "write.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var history = Read();
        if (update != (history.Count > 0)) throw new InvalidDataException(update ? "Run setup first." : "Use update for an existing cache.");
        var destination = Path.Combine(root, digest);
        var archive = destination + ".zip";
        if (!File.Exists(archive))
        {
            var temp = archive + Guid.NewGuid().ToString("N");
            try
            {
                using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
                await using var input = Path.IsPathFullyQualified(source) ? File.OpenRead(source) :
                    Uri.TryCreate(source, UriKind.Absolute, out var url) && url.Scheme == "https" && url.UserInfo == ""
                    ? await client.GetStreamAsync(url, cancellation) : File.OpenRead(Path.GetFullPath(source));
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int size;
                    while ((size = await input.ReadAsync(buffer, cancellation)) > 0)
                    {
                        if (file.Position + size > 1_000_000_000) throw new InvalidDataException("Bundle exceeds the archive limit.");
                        await file.WriteAsync(buffer.AsMemory(0, size), cancellation);
                    }
                    file.Position = 0;
                    if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellation)) != digest)
                        throw new InvalidDataException("Archive digest mismatch.");
                }
                File.Move(temp, archive);
            }
            finally { File.Delete(temp); }
        }
        if (!Directory.Exists(destination)) OfflineAssetInstaller.Install(archive, digest, destination);
        var hashes = new List<string>();
        foreach (var profile in profiles)
            OfflineRuntime.Load(destination, profile, path =>
            {
                var verified = load(path);
                hashes.Add(verified.ManifestSha256);
                return verified;
            });
        var next = new CachedBundle(digest, profiles.ToArray(), hashes.ToArray());
        _ = Open(next);
        cancellation.ThrowIfCancellationRequested();
        history.Add(next);
        Publish(history);
        return next;
    }

    public CachedBundle Rollback()
    {
        using var writer = File.Open(Path.Combine(root, "write.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var history = Read();
        if (history.Count < 2) throw new InvalidDataException("No previous installation.");
        var previous = history[^2];
        var folder = Path.Combine(root, Digest(previous.ArchiveSha256));
        if (!Directory.Exists(folder)) OfflineAssetInstaller.Install(folder + ".zip", previous.ArchiveSha256, folder);
        _ = Open(previous);
        history.RemoveAt(history.Count - 1);
        Publish(history);
        return previous;
    }
}
