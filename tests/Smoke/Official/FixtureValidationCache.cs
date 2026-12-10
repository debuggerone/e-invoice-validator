// Caches fixture validation results for official rule checks.

using EInvoice.Validation;

namespace SmokeCases.Official;

/// <summary>Reuse the result for identical, freshly hashed fixture bytes within one package replay.</summary>
internal sealed class FixtureValidationCache(ProfileRuleRegistry registry, string version, Validator validator)
{
    private const int Capacity = 4096;
    private readonly Dictionary<string, Result> results = new(StringComparer.Ordinal);
    private readonly Queue<string> insertionOrder = new();

    internal Result Validate(byte[] bytes, string sha256)
    {
        if (results.TryGetValue(sha256, out var cached))
            return cached;
        var result = registry.Validate(bytes, version, validator);
        if (results.Count == Capacity)
            results.Remove(insertionOrder.Dequeue());
        results.Add(sha256, result);
        insertionOrder.Enqueue(sha256);
        return result;
    }
}
