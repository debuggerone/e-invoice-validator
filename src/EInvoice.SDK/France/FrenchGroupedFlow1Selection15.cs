// Selects group-specific source lines and VAT breakdowns without claiming a completed flow.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Source-bound group selection; header replacement and complete flow mapping remain outstanding.</summary>
public sealed record FrenchGroupedFlow1Selection15(string InvoiceId, string SourceSha256, byte[] Xml)
{
    public bool FullCoverageEstablished => false;
}

/// <summary>Selects invoice group lines and VAT breakdowns as an intermediate flow 1 mapping step.</summary>
public static class FrenchGroupedFlow1Selection
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    /// <remarks>The caller authenticates the source and UBL gross evidence. The returned XML is an intermediate selection, not a unit invoice or valid flow 1 document.</remarks>
    public static IReadOnlyList<FrenchGroupedFlow1Selection15> Select(byte[] source,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null, XmlInputLimits? inputLimits = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Grouped invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var root = FrenchBoundedXml.Load(snapshot);
        if (root.DescendantsAndSelf(Ds + "Signature").Any() || root.Descendants(Cac + "Signature").Any())
            throw new InvalidDataException("A signed invoice cannot be altered for group selection.");
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
        if (!cii && !ubl) throw new InvalidDataException("Unsupported invoice syntax.");
        var processFields = cii ? root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray() :
            root.Elements(Cbc + "ProfileID").Take(2).ToArray();
        if (processFields.Length != 1 || processFields[0].HasElements) throw new InvalidDataException("The grouped billing process is ambiguous.");
        var process = processFields[0].Value;
        if (cii && ublGroupGrossAmounts is not null || ubl && ublGroupGrossAmounts is null) throw new InvalidDataException("UBL group gross evidence does not match the source syntax.");
        IReadOnlyList<FrenchReportingView15> views = process switch
        {
            "S8" or "B8" or "M8" => cii ? FrenchBidirectional15CiiReader.ReadMultiSeller(snapshot, limits) : FrenchBidirectional15UblReader.ReadMultiSeller(snapshot, ublGroupGrossAmounts!, limits),
            "S9" or "B9" or "M9" => BidirectionalViews(snapshot, cii, ublGroupGrossAmounts, limits),
            _ => throw new InvalidDataException("A grouped billing process is required.")
        };
        if (views.Count is 0 or > 10000) throw new InvalidDataException("The group count is invalid.");
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var results = new List<FrenchGroupedFlow1Selection15>(views.Count);
        foreach (var view in views)
        {
            var copy = new XElement(root);
            var rawLines = cii ? copy.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem").ToArray() :
                copy.Elements(copy.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine").ToArray();
            var selected = view.Details.Select(detail => detail.Id).ToHashSet(StringComparer.Ordinal);
            if (selected.Count != view.Details.Count || selected.Count == 0) throw new InvalidDataException("Group detail identifiers are ambiguous.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in rawLines)
            {
                var ids = cii ? line.Elements(Ram + "AssociatedDocumentLineDocument").Elements(Ram + "LineID").Take(2).ToArray() : line.Elements(Cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !seen.Add(ids[0].Value))
                    throw new InvalidDataException("The source line identity is ambiguous.");
                if (!selected.Contains(ids[0].Value)) line.Remove();
            }
            if (!selected.IsSubsetOf(seen)) throw new InvalidDataException("The selected details do not match the source.");
            var taxes = cii ? copy.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax").ToArray() :
                copy.Elements(Cac + "TaxTotal").Elements(Cac + "TaxSubtotal").ToArray();
            var prefix = "#" + view.InvoiceId + "#";
            foreach (var tax in taxes)
            {
                XElement[] categories = cii ? [tax] : tax.Elements(Cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1) throw new InvalidDataException("A VAT category is ambiguous.");
                var category = categories[0];
                var schemes = cii ? category.Elements(Ram + "TypeCode").Take(2).ToArray() : category.Elements(Cac + "TaxScheme").Elements(Cbc + "ID").Take(2).ToArray();
                var reasons = category.Elements(cii ? Ram + "ExemptionReason" : Cbc + "TaxExemptionReason").Take(2).ToArray();
                if (schemes.Length != 1 || schemes[0].HasElements || schemes[0].Value != "VAT" || reasons.Length != 1 || reasons[0].HasElements ||
                    !reasons[0].Value.StartsWith('#') || reasons[0].Value.IndexOf('#', 1) < 2)
                    throw new InvalidDataException("A tax breakdown cannot be allocated unambiguously to a group.");
                if (!reasons[0].Value.StartsWith(prefix, StringComparison.Ordinal)) tax.Remove();
            }
            results.Add(new(view.InvoiceId, hash, FrenchReporting15DocumentBuilder.SerializeBounded(copy, limits)));
        }
        return results.AsReadOnly();
    }

    private static IReadOnlyList<FrenchReportingView15> BidirectionalViews(byte[] source, bool cii,
        IReadOnlyDictionary<string, string>? gross, XmlInputLimits limits)
    {
        var pair = cii ? FrenchBidirectional15CiiReader.Read(source, limits) : FrenchBidirectional15UblReader.Read(source, gross!, limits);
        return [pair.SelfBilled, pair.Inverse];
    }
}
