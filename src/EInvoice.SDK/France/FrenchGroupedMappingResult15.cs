// Atomic, explicit outcomes for selected-field grouped invoice mapping.
using System.Xml;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected-field unit invoices, or an incomplete outcome without documents.</summary>
public sealed record FrenchGroupedUnitInvoiceResult15(bool Complete, IReadOnlyList<FrenchGroupedUnitInvoice15> Documents, IReadOnlyList<Issue> Issues)
{
    /// <summary>Completion does not establish preservation of every source field.</summary>
    public bool FullCoverageEstablished => false;
}

/// <summary>Selected-field flow 1 candidates, or an incomplete outcome without documents.</summary>
public sealed record FrenchGroupedFlow1Result15(bool Complete, IReadOnlyList<FrenchGroupedFlow1Document15> Documents, IReadOnlyList<Issue> Issues)
{
    /// <summary>Completion does not establish preservation of every source field or conformance.</summary>
    public bool FullCoverageEstablished => false;
}

/// <summary>Explicit, atomic results for grouped multi-seller and bidirectional mappings.</summary>
public static class FrenchGroupedMappingResultBuilder15
{
    /// <summary>Builds selected unit invoices with source-bound allocation facts.</summary>
    public static FrenchGroupedUnitInvoiceResult15 CreateUnits(byte[] source,
        FrenchGroupedHeaderReferenceContext15? referenceContext = null,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            return new(true, FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(source, referenceContext, ublGroupGrossAmounts, inputLimits, schema), []);
        }
        catch (Exception ex) when (IsMappingFailure(ex))
        {
            return new(false, [], [new Issue("conversion", "error", "Grouped unit invoice mapping incomplete: " + ex.Message)]);
        }
    }

    /// <summary>Builds selected flow 1 candidates with source-bound allocation and unit-bound VAT facts.</summary>
    public static FrenchGroupedFlow1Result15 CreateFlow1(byte[] source,
        FrenchGroupedHeaderReferenceContext15? referenceContext = null,
        IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? vatContextsByInvoice = null,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            return new(true, FrenchGroupedFlow1Builder15.CreateWithContexts(source, referenceContext, vatContextsByInvoice, ublGroupGrossAmounts, verifiedDescriptions, inputLimits, schema), []);
        }
        catch (Exception ex) when (IsMappingFailure(ex))
        {
            return new(false, [], [new Issue("conversion", "error", "Grouped flow 1 mapping incomplete: " + ex.Message)]);
        }
    }

    private static bool IsMappingFailure(Exception ex) => ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException;
}
