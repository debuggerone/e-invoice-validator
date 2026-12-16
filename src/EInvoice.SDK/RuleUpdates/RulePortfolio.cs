// Streams fixed-size windows in input order. Checkpoints belong in a private, trusted work directory.
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace EInvoice.SDK.RuleUpdates;

public sealed record PortfolioEntry(string Document, RuleUpdateComparisonResult? Comparison, string? Error);
public sealed record PortfolioLimits(int NewRejections = 0, int SeverityChanges = 0, int AddedFindings = 0);

public sealed class RulePortfolio(RuleUpdateComparison comparison)
{
    public object ActivationEvidence(RuleActivationOutcome outcome)
    {
        var authorization = outcome.Active.Authorization;
        var expected = outcome.RolledBack ? comparison.Previous : comparison.Candidate;
        if (new RulePackageIdentity(authorization.Standard, authorization.Version, authorization.ManifestSha256) != expected ||
            outcome.Active.Package.ManifestSha256 != expected.ManifestSha256)
            throw new InvalidOperationException("The activated package differs from the compared migration.");
        return new { comparison.Previous, comparison.Candidate, outcome.RolledBack, authorization.Scope,
            authorization.Sequence, authorization.Profile };
    }

    public async IAsyncEnumerable<PortfolioEntry> CompareAsync(IEnumerable<string> paths, string privateDirectory,
        int parallelism = 1, [EnumeratorCancellation] CancellationToken cancellation = default)
    {
        if (parallelism is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(parallelism));
        var cache = Path.Combine(privateDirectory, "checkpoints", typeof(RulePortfolio).Module.ModuleVersionId.ToString("N"),
            comparison.Previous.ManifestSha256, comparison.Candidate.ManifestSha256);
        Directory.CreateDirectory(cache);
        foreach (var group in paths.Chunk(parallelism))
        {
            cancellation.ThrowIfCancellationRequested();
            var results = await Task.WhenAll(group.Select(path => Task.Run(() => Evaluate(path, cache, cancellation), cancellation)));
            foreach (var result in results)
            {
                cancellation.ThrowIfCancellationRequested();
                yield return result;
            }
        }
    }

    private PortfolioEntry Evaluate(string path, string cache, CancellationToken cancellation)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length > 40_000_000) throw new InvalidDataException("Invoice exceeds the input limit.");
            var bytes = new byte[checked((int)input.Length)];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new IOException("Invoice changed while reading.");
            var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var file = Path.Combine(cache, digest + ".json");
            if (File.Exists(file) && new FileInfo(file).Length <= 16_000_000)
            {
                try
                {
                    var row = JsonSerializer.Deserialize<RuleUpdateComparisonResult>(File.ReadAllBytes(file));
                    if (row?.InvoiceSha256 == digest && row.OldPackage == comparison.Previous &&
                        row.NewPackage == comparison.Candidate && row.OldResult?.Complete == true &&
                        row.NewResult?.Complete == true && row.Findings is { Added: not null, Removed: not null, SeverityChanged: not null })
                        return new(path, row, null);
                }
                catch (JsonException) { /* A truncated checkpoint is recomputed. */ }
            }
            cancellation.ThrowIfCancellationRequested();
            var result = comparison.Compare(bytes);
            if (result.Findings != null)
            {
                var temp = file + "." + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(result));
                    File.Move(temp, file, true);
                }
                finally { File.Delete(temp); }
            }
            return new(path, result, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new(path, null, ex.GetType().Name);
        }
    }
}
