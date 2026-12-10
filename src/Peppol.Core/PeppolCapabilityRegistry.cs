// Loads and checks supported Peppol document capabilities.

namespace Peppol.Core;

/// <summary>
/// An explicit deployment-provided allowlist of document and process identifier
/// combinations. Populate it from the applicable, current Peppol code lists and
/// deployment profiles; membership alone does not validate document contents.
/// </summary>
public sealed class PeppolCapabilityRegistry
{
    private readonly HashSet<Capability> _allowed;

    public PeppolCapabilityRegistry(IEnumerable<Capability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        _allowed = new HashSet<Capability>();
        foreach (var capability in capabilities)
        {
            ValidateIdentifier(capability);
            _allowed.Add(capability);
        }
        if (_allowed.Count == 0)
            throw new ArgumentException("At least one capability is required.", nameof(capabilities));
    }

    public void Validate(Capability capability)
    {
        ValidateIdentifier(capability);
        if (!_allowed.Contains(capability))
            throw new ArgumentException("Document and process combination is not registered for this environment.", nameof(capability));
    }

    private static void ValidateIdentifier(Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        _ = PeppolIdentifiers.DocumentTypeId(capability);
        _ = PeppolIdentifiers.ProcessId(capability);
        if (!string.Equals(capability.DocumentTypeScheme, "busdox-docid-qns", StringComparison.Ordinal) ||
            !string.Equals(capability.ProcessScheme, "cenbii-procid-ubl", StringComparison.Ordinal))
            throw new ArgumentException("Unsupported document or process identifier scheme.", nameof(capability));
        var document = capability.DocumentType;
        var first = document.IndexOf("::", StringComparison.Ordinal);
        var profile = document.IndexOf("##", StringComparison.Ordinal);
        var last = document.LastIndexOf("::", StringComparison.Ordinal);
        if (first <= 0 || profile <= first + 2 || last <= profile + 2 || last + 2 >= document.Length ||
            document.Any(char.IsWhiteSpace) || capability.Process.Any(char.IsWhiteSpace))
            throw new ArgumentException("Malformed document or process identifier.", nameof(capability));
    }
}
