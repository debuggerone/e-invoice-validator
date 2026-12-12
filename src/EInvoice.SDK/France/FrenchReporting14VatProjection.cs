// Projects the VAT breakdown fields specified by the FNFE 1.4 annex and Flux 10 XSD.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected 1.4 invoice VAT fragments; completeness concerns projection only, not report conformance.</summary>
public sealed record FrenchReporting14VatProjectionResult(bool Complete, IReadOnlyList<string> TaxSubTotals, IReadOnlyList<Issue> Issues)
{
    /// <summary>Source-bound 1.4 invoice-level tax due-date code, when carried out of the CII breakdowns.</summary>
    public string? TaxDueDateTypeCode { get; init; }
    /// <summary>Source tax-point values that have no per-breakdown field in the 1.4 transaction schema.</summary>
    public IReadOnlyList<FrenchReporting14UnmappedTaxPoint> UnmappedTaxPoints { get; init; } = [];
}

/// <summary>A tax-point date or code retained with its zero-based source breakdown position.</summary>
public sealed record FrenchReporting14UnmappedTaxPoint(int SourceIndex, DateOnly? Date, string? Code);

/// <summary>Maps invoice VAT breakdowns to the published FNFE 1.4 Flux 10.1 structure.</summary>
public static class FrenchReporting14VatProjection
{
    /// <summary>Reads a UBL or CII invoice and returns serialized TaxSubTotal fragments in source order.</summary>
    public static FrenchReporting14VatProjectionResult Create(byte[] invoiceXml)
    {
        ArgumentNullException.ThrowIfNull(invoiceXml);
        var snapshot = (byte[])invoiceXml.Clone();
        var parsed = InvoiceXml.Read(snapshot);
        var unsupported = FrenchUnsupportedInvoiceFields.Collect(parsed, "france-invoice-reporting-1.4");
        if (unsupported.Count != 0)
            return new(false, [], unsupported);
        if (!parsed.Succeeded || parsed.Document is null)
            return Incomplete("The source invoice contains unreadable or unsupported data; VAT projection cannot be established.");
        var taxes = parsed.Document.TaxSubtotals;
        if (taxes.Count is 0 or > 10000)
            return Incomplete("The invoice VAT breakdown is missing or exceeds the projection limit.");
        string? ciiDueCode = null;
        if (parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && taxes.Any(tax => tax?.TaxPointDateCode is not null))
        {
            try
            {
                // The neutral reader normalizes CII 5 to UBL 3. Preserve the
                // original 1.4 CII code only when every source breakdown agrees.
                XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                var root = FrenchBoundedXml.Load(snapshot);
                var settlements = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                var sourceTaxes = settlements.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                if (settlements.Length != 1 || sourceTaxes.Length != taxes.Count || sourceTaxes.Any(tax =>
                {
                    var codes = tax.Elements(ram + "DueDateTypeCode").Take(2).ToArray();
                    return codes.Length != 1 || codes[0].HasElements ||
                        codes[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || codes[0].Value != "5";
                })) return Incomplete("The CII tax due-date codes are unsupported or do not agree across breakdowns.");
                ciiDueCode = "5";
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            { return Incomplete("The source CII tax due-date code could not be established."); }
        }
        var fragments = new List<string>(taxes.Count);
        var issues = new List<Issue>();
        var unmappedTaxPoints = new List<FrenchReporting14UnmappedTaxPoint>();
        var taxIndex = 0;
        foreach (var tax in taxes)
        {
            taxIndex++;
            // BT-116..121 map to TT-54..59. The reporting breakdown has no
            // individual tax-point slot; never discard one from the source.
            if (tax is null || tax.TaxSchemeCode != "VAT" || tax.TaxableAmount is null || tax.TaxAmount is null || tax.Percent is null ||
                tax.TaxPointDate is not null || (tax.TaxPointDateCode is not null && !(ciiDueCode == "5" && tax.TaxPointDateCode == "3")))
            {
                if (tax is not null && (tax.TaxPointDate is not null ||
                    (tax.TaxPointDateCode is not null && !(ciiDueCode == "5" && tax.TaxPointDateCode == "3"))))
                    unmappedTaxPoints.Add(new(taxIndex - 1, tax.TaxPointDate, tax.TaxPointDateCode));
                issues.Add(new Issue("france-invoice-reporting-1.4", "information",
                    "The VAT breakdown has missing, unsupported or unrepresentable source fields.", "BR-FR-MAP-VAT")
                { Location = $"/invoice/tax-breakdowns/{taxIndex}" });
                continue;
            }
            var category = new XElement("TaxCategory");
            if (!string.IsNullOrEmpty(tax.CategoryCode)) category.Add(new XElement("Code", tax.CategoryCode));
            category.Add(new XElement("Percent", Number(tax.Percent.Value)));
            if (!string.IsNullOrEmpty(tax.ExemptionReason)) category.Add(new XElement("TaxExemptionReason", tax.ExemptionReason));
            if (!string.IsNullOrEmpty(tax.ExemptionReasonCode)) category.Add(new XElement("TaxExemptionReasonCode", tax.ExemptionReasonCode));
            var subtotal = new XElement("TaxSubTotal", new XElement("TaxableAmount", Number(tax.TaxableAmount.Value)),
                new XElement("TaxAmount", Number(tax.TaxAmount.Value)), category);
            fragments.Add(subtotal.ToString(SaveOptions.DisableFormatting));
        }
        // Never emit a partial set of breakdowns when any source entry cannot be mapped.
        if (issues.Count != 0) return new(false, [], issues.AsReadOnly()) { UnmappedTaxPoints = unmappedTaxPoints.AsReadOnly() };
        return new(true, fragments.AsReadOnly(), []) { TaxDueDateTypeCode = ciiDueCode };
    }

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static FrenchReporting14VatProjectionResult Incomplete(string message) =>
        new(false, [], [new Issue("france-invoice-reporting-1.4", "information", message)]);
}
