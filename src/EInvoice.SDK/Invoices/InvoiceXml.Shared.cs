using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static IReadOnlyList<string?> NoteCodes(IEnumerable<string?> codes)
    {
        var result = codes.ToArray();
        return result.Any(x => x is not null) ? result : Array.Empty<string?>();
    }

    private static void ValidateSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents, InvoiceReadLimits? limits = null)
    {
        if (documents is null || documents.Any(x => x is null))
            throw new ArgumentException("Supporting documents must not be null.");
        long total = 0;
        foreach (var doc in documents)
        {
            if (new[] { doc.Id, doc.Description, doc.Uri, doc.MimeType, doc.FileName }.Any(x => x?.Length > 4096))
                throw new ArgumentException("Supporting document field exceeds the character limit.");
            if (doc.Content is { } content)
            {
                if (content.Length > (limits?.MaxSupportingDocumentBytes ?? MaxSupportingDocumentBytes) ||
                    (total += content.Length) > (limits?.MaxSupportingDocumentTotalBytes ?? MaxSupportingDocumentTotalBytes))
                    throw new ArgumentException("Supporting documents exceed the byte limit.");
                if (string.IsNullOrWhiteSpace(doc.MimeType) || string.IsNullOrWhiteSpace(doc.FileName))
                    throw new ArgumentException("Embedded supporting documents require a MIME type and filename.");
            }
            else if (doc.MimeType is not null || doc.FileName is not null)
                throw new ArgumentException("MIME type and filename require embedded content.");
        }
    }

    private static bool HasAddress(InvoiceParty party) => party.CountryCode is not null || party.Street is not null ||
        party.AdditionalStreet is not null || party.ThirdAddressLine is not null || party.City is not null || party.PostalCode is not null || party.Region is not null;

    private static bool IsExtendedProfile(string? profile) => profile is not null &&
        (profile.Equals("urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended", StringComparison.OrdinalIgnoreCase) ||
         profile.Equals("urn:ferd:CrossIndustryDocument:invoice:1p0:extended", StringComparison.OrdinalIgnoreCase));

    private static string CiiAnchorSignature(XElement element)
    {
        var keys = new List<string>();
        foreach (var node in element.AncestorsAndSelf().Reverse())
        {
            if (node.Name == Ram + "AdditionalReferencedDocument")
                keys.Add("reference:" + Text(node.Element(Ram + "TypeCode")) + "|" + Text(node.Element(Ram + "IssuerAssignedID")));
            else if (node.Name == Ram + "IncludedSupplyChainTradeLineItem")
                keys.Add("line:" + Text(node.Element(Ram + "AssociatedDocumentLineDocument")?.Element(Ram + "LineID")));
            else if (node.Name == Ram + "ApplicableTradeTax")
                keys.Add("tax:" + Text(node.Element(Ram + "CategoryCode")) + "|" + Decimal(node.Element(Ram + "RateApplicablePercent"))?.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
            else if (node.Name == Ram + "SpecifiedTradeSettlementPaymentMeans")
                keys.Add("payment:" + Text(node.Element(Ram + "TypeCode")) + "|" + (Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID"))));
        }
        return string.Join("\n", keys);
    }

    private static void Add(XElement parent, XName name, string? value)
    {
        if (value is not null)
            parent.Add(new XElement(name, value));
    }
    private static void AddAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is null)
            return;
        var element = new XElement(Cbc + name, Format(value));
        if (currency is not null)
            element.SetAttributeValue("currencyID", currency);
        parent.Add(element);
    }
    private static void AddCiiAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is not null)
        {
            var element = new XElement(Ram + name, Format(value));
            if (currency is not null && name == "TaxTotalAmount")
                element.SetAttributeValue("currencyID", currency);
            parent.Add(element);
        }
    }
    private static bool IsAmountCurrency(XElement? element, string? currency, bool allowMissing) => element is not null &&
        ((string?)element.Attribute("currencyID") is { } amountCurrency ? string.Equals(amountCurrency, currency, StringComparison.Ordinal) : allowMissing);
    private static decimal? DocumentTaxAmount(XElement? summation, string? currency) =>
        Decimal(summation?.Elements(Ram + "TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, currency, allowMissing: true)));
    private static decimal? AccountingTaxAmount(XElement? summation, string? currency, string? taxCurrency) =>
        taxCurrency is null || taxCurrency == currency ? null : Decimal(summation?.Elements(Ram + "TaxTotalAmount").FirstOrDefault(x => IsAmountCurrency(x, taxCurrency, allowMissing: false)));
    private static bool? Bool(XElement? element) => element is null ? null : XmlConvert.ToBoolean(Text(element)!);
    private static decimal? CiiAmount(XElement? parent, string name) => Decimal(parent?.Element(Ram + name));
    private static string? Text(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value.Trim();
    private static string? RawText(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value;
    private static string? CiiTaxPointCode(string? code) => code switch { "5" => "3", "29" => "35", "72" => "432", _ => null };
    private static string? UblTaxPointCode(string? code) => code switch { "3" => "5", "35" => "29", "432" => "72", _ => null };
    private static DateOnly? Date(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static DateOnly? CiiDate(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
    private sealed class RoundedDecimal { }

    private static decimal? Decimal(XElement? element)
    {
        if (element is null)
            return null;
        var text = Text(element)!;
        var value = decimal.Parse(text, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture);
        if (CanonicalDecimal(text) != CanonicalDecimal(value.ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
            element.Annotation<RoundedDecimal>() is null)
            element.AddAnnotation(new RoundedDecimal());
        return value;
    }

    private static string CanonicalDecimal(string text)
    {
        var negative = text.StartsWith('-');
        if (text.StartsWith('-') || text.StartsWith('+'))
            text = text[1..];
        var parts = text.Split('.');
        var integer = parts[0].TrimStart('0');
        var fraction = parts.Length > 1 ? parts[1].TrimEnd('0') : "";
        if (integer.Length == 0)
            integer = "0";
        return (negative && (integer != "0" || fraction.Length != 0) ? "-" : "") + integer + (fraction.Length == 0 ? "" : "." + fraction);
    }

    private static void RecordDecimalLosses(XElement root, List<string> losses)
    {
        foreach (var element in root.DescendantsAndSelf().Where(x => x.Annotation<RoundedDecimal>() is not null))
            losses.Add(SourcePath(element) + " (numeric value rounded to decimal precision)");
    }
    private static decimal? Amount(XElement? element) => Decimal(element);
    private static string? Format(decimal? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static InvoiceReadResult Failure(string message) => new(null, Array.Empty<string>(), [new Issue("document", "error", message)]);
}
