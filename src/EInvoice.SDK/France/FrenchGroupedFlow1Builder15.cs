// Composes selected grouped unit invoices with selected flow 1 mappings.
using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A selected-field grouped flow 1 candidate and its source and unit invoice identities.</summary>
public sealed record FrenchGroupedFlow1Document15(string InvoiceId, string SourceSha256, string UnitInvoiceSha256, byte[] Xml)
{
    public bool FullCoverageEstablished => false;
    public bool SelectedSchemaChecked { get; init; }
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Builds selected-field flow 1 candidates from grouped source invoices.</summary>
public static class FrenchGroupedFlow1Builder15
{
    /// <remarks>The caller authenticates source, optional group gross amounts, VATEX descriptions and selected schema. Source preservation and flow coverage remain partial.</remarks>
    public static IReadOnlyList<FrenchGroupedFlow1Document15> Create(byte[] source,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var sourceHash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var units = FrenchGroupedUnitInvoiceBuilder15.Create(snapshot, ublGroupGrossAmounts, limits);
        var results = new List<FrenchGroupedFlow1Document15>(units.Count);
        foreach (var unit in units)
        {
            if (!string.Equals(unit.SourceSha256, sourceHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected unit invoice is not bound to the captured source.");
            var mapped = FrenchInvoice15Flow1Builder.Create(unit.Xml, verifiedDescriptions, limits, schema);
            results.Add(new(unit.InvoiceId, sourceHash, mapped.SourceSha256, mapped.Xml)
            {
                SelectedSchemaChecked = mapped.SelectedSchemaChecked,
                SchemaDescriptorSha256 = mapped.SchemaDescriptorSha256
            });
        }
        return results.AsReadOnly();
    }
}
