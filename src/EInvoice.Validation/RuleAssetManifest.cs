// Verifies and captures trusted rule bundle assets.

using System.Security.Cryptography;

namespace EInvoice.Validation;

public sealed record RuleAsset(string Path, string Sha256);
public sealed record RuleAssetManifest(string Version, string Source, string License, IReadOnlyList<RuleAsset> Assets)
{
    /// <summary>Verify an extracted local bundle against a trusted manifest before registration.
    /// The bundle directory must be controlled by the application, not writable by invoice senders.</summary>
    public void Verify(string directory) => _ = ReadAssets(directory, false);

    internal IReadOnlyDictionary<string, byte[]> Capture(string directory) => ReadAssets(directory, true);

    private IReadOnlyDictionary<string, byte[]> ReadAssets(string directory, bool capture)
    {
        if (string.IsNullOrWhiteSpace(Version) || string.IsNullOrWhiteSpace(Source) || string.IsNullOrWhiteSpace(License) || Assets is null || Assets.Count == 0)
            throw new InvalidDataException("Incomplete rule asset manifest");
        if (!Uri.TryCreate(Source, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Expected HTTPS provenance");
        var root = System.IO.Path.GetFullPath(directory);
        if (capture && Assets.Count > 4096)
            throw new InvalidDataException("Rule package exceeds asset count limit");
        long totalBytes = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var asset in Assets)
        {
            if (asset is null || string.IsNullOrWhiteSpace(asset.Path) || asset.Path.Contains('\\') || asset.Path.Contains(':') ||
               asset.Path.Split('/').Any(p => p is "" or "." or "..") || System.IO.Path.IsPathRooted(asset.Path) || !seen.Add(asset.Path))
                throw new InvalidDataException("Invalid or duplicate rule asset path");
            if (asset.Sha256 is null || asset.Sha256.Length != 64 || !asset.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid SHA-256 digest");
            using var stream = SecureRuleFile.Open(root, asset.Path);
            if (capture)
            {
                var length = stream.Length;
                if (length > 64_000_000)
                    throw new InvalidDataException("Rule asset exceeds byte limit");
                totalBytes += length;
                if (totalBytes > 512_000_000)
                    throw new InvalidDataException("Rule package exceeds total byte limit");
                var bytes = new byte[checked((int)length)];
                stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1)
                    throw new InvalidDataException("Rule asset changed while reading");
                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(asset.Sha256)))
                    throw new InvalidDataException("Rule asset checksum mismatch");
                snapshot.Add(asset.Path, bytes);
            }
            else if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), Convert.FromHexString(asset.Sha256)))
                throw new InvalidDataException("Rule asset checksum mismatch");
        }
        return snapshot;
    }
}
