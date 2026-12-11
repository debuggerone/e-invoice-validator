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
    /// <summary>Whether the captured source passed the selected source schema.</summary>
    public bool SourceSchemaChecked { get; init; }
    public string? SourceSchemaDescriptorSha256 { get; init; }
    /// <summary>Digest of supplied UBL gross evidence, when applicable; this does not authenticate it.</summary>
    public string? GroupGrossEvidenceSha256 { get; init; }
}

/// <summary>Builds selected-field flow 1 candidates from grouped source invoices.</summary>
public static class FrenchGroupedFlow1Builder15
{
    /// <remarks>The caller authenticates source, optional group gross amounts, VATEX descriptions and selected schema. Source preservation and flow coverage remain partial.</remarks>
    public static IReadOnlyList<FrenchGroupedFlow1Document15> Create(byte[] source,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
        => CreateWithVatContexts(source, null, ublGroupGrossAmounts, verifiedDescriptions, inputLimits, schema);

    /// <summary>Builds selected flow candidates with authenticated VAT context keyed by unit invoice ID.</summary>
    /// <remarks>Each context must bind the exact generated unit invoice hash, obtainable from the unit-invoice builder.</remarks>
    public static IReadOnlyList<FrenchGroupedFlow1Document15> CreateWithVatContexts(byte[] source,
        IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? vatContextsByInvoice,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
        => CreateWithContexts(source, null, vatContextsByInvoice, ublGroupGrossAmounts, verifiedDescriptions, inputLimits, schema);

    /// <summary>Checks an authenticated source schema and an independently selected target schema around grouped mapping.</summary>
    /// <remarks>The caller authenticates the descriptors and their assessment dates. Schema acceptance does not establish full mapping coverage.</remarks>
    public static IReadOnlyList<FrenchGroupedFlow1Document15> CreateWithSchemas(byte[] source,
        FrenchExchangeSchemaValidator sourceSchema, FrenchExchangeSchemaValidator targetSchema,
        DateOnly? sourceAssessmentDate, DateOnly? targetAssessmentDate,
        FrenchGroupedHeaderReferenceContext15? referenceContext = null,
        IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? vatContextsByInvoice = null,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null, XmlInputLimits? inputLimits = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourceSchema);
        ArgumentNullException.ThrowIfNull(targetSchema);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var sourceResult = sourceSchema.CheckInvoice(snapshot, limits, sourceAssessmentDate);
        if (!sourceResult.Complete || !sourceResult.SchemaConformant)
            throw new InvalidDataException("The selected source schema did not accept the captured grouped invoice.");
        var results = CreateWithContexts(snapshot, referenceContext, vatContextsByInvoice, ublGroupGrossAmounts, verifiedDescriptions, limits);
        var accepted = new List<FrenchGroupedFlow1Document15>(results.Count);
        foreach (var result in results)
        {
            var targetResult = targetSchema.CheckInvoice(result.Xml, limits, targetAssessmentDate);
            if (!targetResult.Complete || !targetResult.SchemaConformant)
                throw new InvalidDataException("The selected target schema did not accept a grouped flow 1 candidate.");
            accepted.Add(result with
            {
                SourceSchemaChecked = true,
                SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256,
                SelectedSchemaChecked = true,
                SchemaDescriptorSha256 = targetSchema.DescriptorSha256
            });
        }
        return accepted.AsReadOnly();
    }

    /// <summary>Builds candidates with source-bound shared-reference and unit-bound VAT context.</summary>
    public static IReadOnlyList<FrenchGroupedFlow1Document15> CreateWithContexts(byte[] source,
        FrenchGroupedHeaderReferenceContext15? referenceContext,
        IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? vatContextsByInvoice,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var grossSnapshot = ublGroupGrossAmounts is null ? null : new Dictionary<string, string>(ublGroupGrossAmounts, StringComparer.Ordinal);
        var descriptionSnapshot = verifiedDescriptions is null ? null : new Dictionary<string, string>(verifiedDescriptions, StringComparer.Ordinal);
        var vatSnapshot = vatContextsByInvoice is null ? null : new Dictionary<string, FrenchInvoice15Flow1VatContext>(vatContextsByInvoice, StringComparer.Ordinal);
        var sourceHash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var units = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(snapshot, referenceContext, grossSnapshot, limits);
        var unitIds = units.Select(unit => unit.InvoiceId).ToHashSet(StringComparer.Ordinal);
        if (unitIds.Count != units.Count || (vatSnapshot is not null && (vatSnapshot.Count != units.Count || vatSnapshot.Count > 10000 ||
            vatSnapshot.Any(item => string.IsNullOrWhiteSpace(item.Key) || item.Value is null || !unitIds.Contains(item.Key)))))
            throw new InvalidDataException("A VAT context does not match a generated unit invoice.");
        var results = new List<FrenchGroupedFlow1Document15>(units.Count);
        foreach (var unit in units)
        {
            if (!string.Equals(unit.SourceSha256, sourceHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected unit invoice is not bound to the captured source.");
            FrenchInvoice15Flow1VatContext? vatContext = null;
            if (vatSnapshot is not null) vatSnapshot.TryGetValue(unit.InvoiceId, out vatContext);
            var mapped = FrenchInvoice15Flow1Builder.CreateGrouped(unit.Xml, vatContext, descriptionSnapshot, limits, schema, unit.InvoiceId);
            results.Add(new(unit.InvoiceId, sourceHash, mapped.SourceSha256, mapped.Xml)
            {
                SelectedSchemaChecked = mapped.SelectedSchemaChecked,
                SchemaDescriptorSha256 = mapped.SchemaDescriptorSha256,
                GroupGrossEvidenceSha256 = unit.GroupGrossEvidenceSha256
            });
        }
        return results.AsReadOnly();
    }
}
