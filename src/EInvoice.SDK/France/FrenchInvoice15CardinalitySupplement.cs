// Checks changed French field cardinalities without inferring optional parent groups.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected current-edition field cardinalities in invoice XML.</summary>
public static class FrenchInvoice15CardinalitySupplement
{
    private static readonly HashSet<string> LineBasedProfiles = new(StringComparer.Ordinal)
    {
        "urn:cen.eu:en16931:2017",
        "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr",
        "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"
    };
    /// <summary>Checks required values inside order, exchange-rate and CII note groups when those groups are present.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var issues = new List<Issue>();
            var complete = true;
            void RequireOne(IEnumerable<XElement> parents, XName child, string field)
            {
                foreach (var parent in parents)
                {
                    var values = parent.Elements(child).Take(2).ToArray();
                    if (values.Length != 1 || values[0].HasElements || string.IsNullOrWhiteSpace(values[0].Value))
                    {
                        issues.Add(new Issue("france-invoice-cardinality", "error", $"{field} must occur once with a value when its parent is present.", "AFNOR-CARDINALITY-" + field));
                        break;
                    }
                }
            }
            void RequirePath(IEnumerable<XElement> parents, XName first, XName second, XName? third, string field)
            {
                foreach (var parent in parents)
                {
                    var containers = parent.Elements(first).Take(2).ToArray();
                    var children = containers.Length == 1 ? containers[0].Elements(second).Take(2).ToArray() : [];
                    var values = third is null || children.Length != 1 ? children : children[0].Elements(third).Take(2).ToArray();
                    if (containers.Length != 1 || (third is not null && children.Length != 1) || values.Length != 1 ||
                        values[0].HasElements || string.IsNullOrWhiteSpace(values[0].Value))
                    {
                        issues.Add(new Issue("france-invoice-cardinality", "error", $"{field} must occur once with a value in its required group.", "AFNOR-CARDINALITY-" + field));
                        break;
                    }
                }
            }
            void RequireUnit(IEnumerable<XElement> quantities)
            {
                if (quantities.Any(quantity => string.IsNullOrWhiteSpace((string?)quantity.Attribute("unitCode"))))
                    issues.Add(new Issue("france-invoice-cardinality", "error", "A billed quantity requires a unit code.", "AFNOR-CARDINALITY-BT-130"));
            }
            void RequireDocumentField(IEnumerable<XElement> elements, string field)
            {
                var values = elements.Take(2).ToArray();
                if (values.Length != 1 || values[0].HasElements || string.IsNullOrWhiteSpace(values[0].Value))
                    issues.Add(new Issue("france-invoice-cardinality", "error", $"{field} must occur once with a value in the document totals.", "AFNOR-CARDINALITY-" + field));
            }
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var lines = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "IncludedSupplyChainTradeLineItem")).ToArray();
                var profile = (string?)root.Element(cii + "ExchangedDocumentContext")?.Element(ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(ram + "ID");
                if (profile is not null && LineBasedProfiles.Contains(profile) && lines.Length == 0)
                    issues.Add(new Issue("france-invoice-cardinality", "error", "This invoice profile requires at least one invoice line.", "AFNOR-CARDINALITY-BG-25"));
                string? Subtype(XElement line) => (string?)line.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineStatusReasonCode");
                var quantifiedLines = lines.Where(line => Subtype(line) != "GROUP");
                var detailLines = lines.Where(line => Subtype(line) is null or "DETAIL");
                RequirePath(lines, ram + "AssociatedDocumentLineDocument", ram + "LineID", null, "BT-126");
                RequirePath(quantifiedLines, ram + "SpecifiedLineTradeDelivery", ram + "BilledQuantity", null, "BT-129");
                RequireUnit(lines.Elements(ram + "SpecifiedLineTradeDelivery").Elements(ram + "BilledQuantity"));
                RequirePath(lines, ram + "SpecifiedLineTradeSettlement", ram + "SpecifiedTradeSettlementLineMonetarySummation", ram + "LineTotalAmount", "BT-131");
                RequirePath(detailLines, ram + "SpecifiedLineTradeAgreement", ram + "NetPriceProductTradePrice", ram + "ChargeAmount", "BT-146");
                RequirePath(lines, ram + "SpecifiedTradeProduct", ram + "Name", null, "BT-153");
                var totals = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").ToArray();
                foreach (var (field, name) in new[] { ("BT-106", "LineTotalAmount"), ("BT-109", "TaxBasisTotalAmount"),
                    ("BT-112", "GrandTotalAmount"), ("BT-115", "DuePayableAmount") })
                    RequireDocumentField(totals.Elements(ram + name), field);
                var taxEntries = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "ApplicableTradeTax").ToArray();
                if (taxEntries.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                    type.HasElements || string.IsNullOrWhiteSpace(type.Value))) complete = false;
                if (taxEntries.Length == 0 || taxEntries.All(tax =>
                    tax.Elements(ram + "TypeCode").Take(2).ToArray() is [var type] &&
                    !type.HasElements && !string.IsNullOrWhiteSpace(type.Value) && type.Value != "VAT"))
                    issues.Add(new Issue("france-invoice-cardinality", "error", "At least one VAT breakdown is required.", "AFNOR-CARDINALITY-BG-23"));
                var vatEntries = taxEntries.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT");
                RequireOne(vatEntries, ram + "BasisAmount", "BT-116");
                RequireOne(vatEntries, ram + "CalculatedAmount", "BT-117");
                RequireOne(vatEntries, ram + "CategoryCode", "BT-118");
                RequireOne(root.Elements(cii + "ExchangedDocument").SelectMany(d => d.Elements(ram + "IncludedNote")), ram + "Content", "BT-22");
                RequireOne(lines.SelectMany(l => l.Elements(ram + "AssociatedDocumentLineDocument")).SelectMany(d => d.Elements(ram + "IncludedNote")), ram + "Content", "BT-127");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var lineName = root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine";
                var quantityName = root.Name.LocalName == "Invoice" ? cbc + "InvoicedQuantity" : cbc + "CreditedQuantity";
                var lines = root.Elements(lineName).ToArray();
                var profile = (string?)root.Element(cbc + "CustomizationID");
                if (profile is not null && LineBasedProfiles.Contains(profile) && lines.Length == 0)
                    issues.Add(new Issue("france-invoice-cardinality", "error", "This invoice profile requires at least one invoice line.", "AFNOR-CARDINALITY-BG-25"));
                var invoiceId = (string?)root.Element(cbc + "ID");
                string? Subtype(XElement line) => line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference")
                    .Where(reference => invoiceId is not null && (string?)reference.Element(cbc + "ID") == invoiceId)
                    .Select(reference => (string?)reference.Element(cbc + "DocumentStatusCode")).FirstOrDefault(value => value is not null);
                var quantifiedLines = lines.Where(line => Subtype(line) != "GROUP");
                var detailLines = lines.Where(line => Subtype(line) is null or "DETAIL");
                RequireOne(lines, cbc + "ID", "BT-126");
                RequireOne(quantifiedLines, quantityName, "BT-129");
                RequireUnit(lines.Elements(quantityName));
                RequireOne(lines, cbc + "LineExtensionAmount", "BT-131");
                RequirePath(detailLines, cac + "Price", cbc + "PriceAmount", null, "BT-146");
                RequirePath(lines, cac + "Item", cbc + "Name", null, "BT-153");
                var totals = root.Elements(cac + "LegalMonetaryTotal").ToArray();
                foreach (var (field, name) in new[] { ("BT-106", "LineExtensionAmount"), ("BT-109", "TaxExclusiveAmount"),
                    ("BT-112", "TaxInclusiveAmount"), ("BT-115", "PayableAmount") })
                    RequireDocumentField(totals.Elements(cbc + name), field);
                var taxEntries = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").ToArray();
                if (taxEntries.Any(tax => tax.Elements(cac + "TaxCategory").Take(2).ToArray() is not [var category] ||
                    category.Elements(cac + "TaxScheme").Take(2).ToArray() is not [var scheme] ||
                    scheme.Elements(cbc + "ID").Take(2).ToArray() is not [var type] ||
                    type.HasElements || string.IsNullOrWhiteSpace(type.Value))) complete = false;
                if (taxEntries.Length == 0 || taxEntries.All(tax =>
                    tax.Elements(cac + "TaxCategory").Take(2).ToArray() is [var category] &&
                    category.Elements(cac + "TaxScheme").Take(2).ToArray() is [var scheme] &&
                    scheme.Elements(cbc + "ID").Take(2).ToArray() is [var type] &&
                    !type.HasElements && !string.IsNullOrWhiteSpace(type.Value) && type.Value != "VAT"))
                    issues.Add(new Issue("france-invoice-cardinality", "error", "At least one VAT breakdown is required.", "AFNOR-CARDINALITY-BG-23"));
                var vatEntries = taxEntries.Where(tax => (string?)tax.Element(cac + "TaxCategory")?.Element(cac + "TaxScheme")?.Element(cbc + "ID") == "VAT");
                RequireOne(vatEntries, cbc + "TaxableAmount", "BT-116");
                RequireOne(vatEntries, cbc + "TaxAmount", "BT-117");
                RequirePath(vatEntries, cac + "TaxCategory", cbc + "ID", null, "BT-118");
                RequireOne(root.Elements(cac + "OrderReference"), cbc + "ID", "BT-13");
                RequireOne(root.Elements(cac + "TaxExchangeRate"), cbc + "CalculationRate", "BT-167");
            }
            else return new(false, [new Issue("france-invoice-cardinality", "information", "The invoice syntax could not be established.")]);
            if (!complete) issues.Add(new Issue("france-invoice-cardinality", "information", "At least one tax breakdown cannot be identified unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-cardinality", "information", "Invoice field cardinalities could not be checked.")]);
        }
    }
}
