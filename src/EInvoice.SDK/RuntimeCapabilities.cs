// Describes SDK integrations and the exact registered rule profiles.

using EInvoice.Validation;

namespace EInvoice.SDK;

public sealed record RuntimeCapabilities(
    IReadOnlyList<string> JsonContractVersions,
    IReadOnlyList<string> InvoiceSyntaxes,
    IReadOnlyList<ProfileRuleRegistration> Profiles,
    IReadOnlyList<string> PdfAdapters,
    IReadOnlyList<string> TransportAdapters)
{
    /// <summary>Document formats accepted by SDK operations, subject to operation-specific configuration and mapping limits.</summary>
    public IReadOnlyList<string> InputFormats { get; init; } = ["invoice-json-v1", "invoice-xml", "pdf"];
    /// <summary>Document formats produced by SDK operations, subject to operation-specific configuration and mapping limits.</summary>
    public IReadOnlyList<string> OutputFormats { get; init; } = ["json", "invoice-xml", "hybrid-pdf", "html"];
    public IReadOnlyList<string> ProvisioningAdapters { get; init; } = ["OfflineAssetInstaller", "OfflineRuntime"];
    /// <summary>PDF/A levels available through configured extraction and comparison adapters.</summary>
    public IReadOnlyList<string> PdfA3Levels { get; init; } = ["3a", "3b", "3u"];
    /// <summary>Available associated-file relationship policies.</summary>
    public IReadOnlyList<string> HybridJurisdictions { get; init; } = ["factur-x", "germany"];
    /// <summary>HTML rendering is available without a configured PDF backend for XML input.</summary>
    public bool HtmlRendering { get; init; } = true;
}
