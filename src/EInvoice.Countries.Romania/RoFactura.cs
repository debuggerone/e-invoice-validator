// Romanian CIUS-RO validation over the existing shared UBL and CII readers and writers.
using System.Xml.Linq;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Romania;

public sealed class RoFactura(string directory) : NationalInvoice
{
    public const string Profile = "urn:cen.eu:en16931:2017#compliant#urn:efactura.mfinante.ro:CIUS-RO:1.0.1";
    public override string Id => Profile;
    private readonly RomanianSchemas schemas = new(directory);
    private static readonly HashSet<string> Counties = ("AB AG AR B BC BH BN BR BT BV BZ CJ CL CS CT CV DB DJ " +
        "GJ GL GR HD HR IF IL IS MH MM MS NT OT PH SB SJ SM SV TL TM TR VL VN VS").Split(' ')
        .Select(code => "RO-" + code).ToHashSet(StringComparer.Ordinal);

    protected override InvoiceDocument Prepare(InvoiceDocument model) =>
        string.IsNullOrEmpty(model.CustomizationId) ? model with { CustomizationId = Profile } : model;

    protected override XDocument Generate(InvoiceDocument model)
    {
        var syntax = model.Syntax == InvoiceSyntax.CrossIndustryInvoice ? model.Syntax :
            model.TypeCode == "381" ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice;
        return NationalXml.Parse(InvoiceXml.Write(model with { Syntax = syntax, CustomizationId = Profile }));
    }

    public static string Standard(XDocument document) => document.Root!.Name.ToString() switch
    {
        "{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice" => "UBL",
        "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote" => "CN",
        "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice" => "CII",
        _ => throw new InvalidDataException("Expected UBL Invoice, CreditNote or CII D16B.")
    };

    protected override void Check(XDocument xml)
    {
        var standard = Standard(xml);
        schemas.Validate(xml);
        var read = InvoiceXml.Read(NationalXml.Serialize(xml));
        if (!read.Succeeded || read.Document is not { } d) throw new InvalidDataException("Invalid Romanian invoice.");
        Require(d.CustomizationId == Profile, "BR-RO-001");
        Require(d.Id?.Any(char.IsAsciiDigit) == true, "BR-RO-010");
        Require(d.TypeCode is "380" or "389" or "384" or "381" or "751" &&
            (standard == "CII" || (standard == "CN") == (d.TypeCode == "381")), "BR-RO-020");
        Require(d.CurrencyCode == "RON" || d.TaxAccountingCurrencyCode == "RON" && d.TaxAccountingAmount != null, "BR-RO-030");
        Require(d.TaxPointDateCode is null or "3" or "35" or "432", "BR-RO-040");
        Require(d.IssueDate != null && !string.IsNullOrWhiteSpace(d.CurrencyCode) && d.Lines.Count > 0 &&
            d.TaxSubtotals.Count > 0 && d.Totals?.PayableAmount != null, "RO-CORE");
        Require(!string.IsNullOrWhiteSpace(d.Seller?.VatId) || !string.IsNullOrWhiteSpace(d.TaxRepresentative?.VatId)
            || !string.IsNullOrWhiteSpace(d.Seller?.TaxRegistrationId), "BR-RO-065");
        Require(!string.IsNullOrWhiteSpace(d.Buyer?.CompanyId) || !string.IsNullOrWhiteSpace(d.Buyer?.VatId), "BR-RO-120");
        foreach (var p in new[] { d.Seller, d.Buyer })
        {
            if (p == null || string.IsNullOrWhiteSpace(p.Name)) throw new InvalidDataException("RO-PARTY");
            Address(new(p.Street,p.AdditionalStreet,p.ThirdAddressLine,p.City,p.PostalCode,p.Region,p.CountryCode), "party");
            Length(200,p.Name,p.TradingName);
            Length(100,p.ContactName,p.ContactTelephone,p.ContactEmail);
        }
        if (d.TaxRepresentative != null) Address(d.TaxRepresentative.Address,"representative");
        if (d.Delivery?.Address != null) Address(d.Delivery.Address,"delivery");
        Require(d.AdditionalNotes.Count + (d.Note == null ? 0 : 1) <= 20, "BR-RO-A020");
        Require(d.SupportingDocuments.Count <= 50, "BR-RO-A050");
        Require(d.AdditionalInvoiceReferences.Count + (d.ReferencedInvoiceId == null ? 0 : 1) <= 500, "BR-RO-A500");
        Length(140,d.PaymentReference);
        Length(200,d.Id,d.ContractReference,d.PurchaseOrderReference,d.SalesOrderReference,d.ProjectReference);
        Length(300,d.PaymentTerms);
        long totalBytes = 0;
        foreach (var node in xml.Descendants())
        {
            if (node.Name.LocalName is "EmbeddedDocumentBinaryObject" or "AttachmentBinaryObject")
                totalBytes += System.Convert.FromBase64String(node.Value).Length;
            if (!node.HasElements && node.Name.LocalName.EndsWith("Amount", StringComparison.Ordinal) &&
                node.Parent?.Name.LocalName is not ("Price" or "GrossPriceProductTradePrice" or "NetPriceProductTradePrice"))
            {
                var value = node.Value.Trim();
                if (value.IndexOf('.') is var dot && dot >= 0) Require(value.Length - dot <= 3,"BR-RO-Z2");
            }
        }
        Require(totalBytes <= 3_000_000, "BR-RO-230");
        var t = d.Totals!;
        Require(t.TaxExclusiveAmount != null && t.TaxAmount != null && t.TaxInclusiveAmount == t.TaxExclusiveAmount + t.TaxAmount &&
            t.PayableAmount == t.TaxInclusiveAmount - (t.PrepaidAmount ?? 0) + (t.PayableRoundingAmount ?? 0), "RO-TOTAL");
        Require(d.Lines.All(l => l.NetAmount != null) && d.Lines.Sum(l => l.NetAmount) == t.LineExtensionAmount &&
            t.LineExtensionAmount - (t.AllowanceTotalAmount ?? 0) + (t.ChargeTotalAmount ?? 0) == t.TaxExclusiveAmount, "RO-LINES");
        Require(d.TaxSubtotals.Sum(x => x.TaxAmount) == t.TaxAmount &&
            d.TaxSubtotals.Sum(x => x.TaxableAmount) == t.TaxExclusiveAmount, "RO-VAT");
    }

    private static void Length(int max, params string?[] values) =>
        Require(values.All(v => v == null || v.Length <= max), $"BR-RO-L{max:000}");

    private static void Address(InvoicePostalAddress? address, string role)
    {
        bool rep = role == "representative", delivery = role == "delivery";
        if (address == null || string.IsNullOrWhiteSpace(address.Street))
            throw new InvalidDataException(rep ? "BR-RO-140" : delivery ? "BR-RO-180" : "BR-RO-080");
        Require(!string.IsNullOrWhiteSpace(address.City), rep ? "BR-RO-150" : delivery ? "BR-RO-200" : "BR-RO-090");
        Require(!string.IsNullOrWhiteSpace(address.CountryCode), "RO-COUNTRY");
        Length(20,address.PostalCode);
        Length(50,address.City);
        Length(100,address.AdditionalStreet,address.ThirdAddressLine);
        Length(150,address.Street);
        if (delivery) Require(!string.IsNullOrWhiteSpace(address.Region),"BR-RO-210");
        if (address.CountryCode != "RO") return;
        Require(address.Region != null && Counties.Contains(address.Region), rep ? "BR-RO-170" : delivery ? "BR-RO-210" : "BR-RO-110");
        if (address.Region == "RO-B")
            Require(address.City!.Replace(" ","",StringComparison.Ordinal).ToUpperInvariant() is
                "SECTOR1" or "SECTOR2" or "SECTOR3" or "SECTOR4" or "SECTOR5" or "SECTOR6", rep ? "BR-RO-160" : "BR-RO-100");
    }
}
