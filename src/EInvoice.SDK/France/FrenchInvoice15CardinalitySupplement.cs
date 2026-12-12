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
        "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic",
        "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr",
        "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"
    };
    private static bool HasExtendedLines(string? profile) => profile is
        "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr" or
        "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static bool HasLineRequirements(string? profile) => profile is
        "urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" || HasExtendedLines(profile);
    /// <summary>Checks required values inside order, exchange-rate and CII note groups when those groups are present.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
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
                var totals = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").ToArray();
                foreach (var (field, name) in new[] { ("BT-106", "LineTotalAmount"), ("BT-109", "TaxBasisTotalAmount"),
                    ("BT-112", "GrandTotalAmount"), ("BT-115", "DuePayableAmount") })
                    RequireDocumentField(totals.Elements(ram + name), field);
                var lines = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "IncludedSupplyChainTradeLineItem")).ToArray();
                var profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
                var profile = profiles.Length == 1 && !profiles[0].HasElements ? profiles[0].Value : null;
                if (profile is not null && LineBasedProfiles.Contains(profile) && lines.Length == 0)
                    issues.Add(new Issue("france-invoice-cardinality", "error", "This invoice profile requires at least one invoice line.", "AFNOR-CARDINALITY-BG-25"));
                string? Subtype(XElement line)
                {
                    var documents = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                    if (documents.Length > 1) throw new InvalidDataException("Ambiguous line document.");
                    var statuses = documents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(status => status.HasElements || status.Value is not ("DETAIL" or "GROUP" or "INFORMATION")))
                        throw new InvalidDataException("Ambiguous line subtype.");
                    return statuses.SingleOrDefault()?.Value;
                }
                if (lines.Length > 0 && !HasLineRequirements(profile)) complete = false;
                var detailLines = HasExtendedLines(profile) ? lines.Where(line => Subtype(line) is null or "DETAIL").ToArray() :
                    HasLineRequirements(profile) ? lines : [];
                RequirePath(lines, ram + "AssociatedDocumentLineDocument", ram + "LineID", null, "BT-126");
                RequirePath(detailLines, ram + "SpecifiedLineTradeDelivery", ram + "BilledQuantity", null, "BT-129");
                RequireUnit(lines.Elements(ram + "SpecifiedLineTradeDelivery").Elements(ram + "BilledQuantity"));
                RequirePath(detailLines, ram + "SpecifiedLineTradeSettlement", ram + "SpecifiedTradeSettlementLineMonetarySummation", ram + "LineTotalAmount", "BT-131");
                if (profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")
                {
                    foreach (var line in lines)
                    {
                        var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                        if (agreements.Length > 1) { complete = false; continue; }
                        foreach (var (name, rule) in new[] { ("GrossPriceProductTradePrice", "BR-FXEXT-13"), ("NetPriceProductTradePrice", "BR-FXEXT-14") })
                        {
                            var groups = agreements.Elements(ram + name).ToArray();
                            if (groups.Any(group => group.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                                group.Elements(ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value))))
                            { complete = false; continue; }
                            if (groups.Count(group => !group.Elements(ram + "TypeCode").Any()) > 1)
                                issues.Add(new Issue("france-invoice-cardinality", "error", "At most one applied item price group is permitted on a line.", rule));
                        }
                    }
                    foreach (var line in detailLines)
                    {
                        var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                        if (agreements.Length != 1)
                        {
                            issues.Add(new Issue("france-invoice-cardinality", "error", "BT-146 requires one line agreement and one applied net price.", "AFNOR-CARDINALITY-BT-146"));
                            continue;
                        }
                        var prices = agreements[0].Elements(ram + "NetPriceProductTradePrice").ToArray();
                        if (prices.Any(price => price.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                            price.Elements(ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value))))
                        {
                            complete = false;
                            continue;
                        }
                        var applied = prices.Where(price => !price.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                        var amounts = applied.Length == 1 ? applied[0].Elements(ram + "ChargeAmount").Take(2).ToArray() : [];
                        if (applied.Length != 1 || amounts.Length != 1 || amounts[0].HasElements || string.IsNullOrWhiteSpace(amounts[0].Value))
                            issues.Add(new Issue("france-invoice-cardinality", "error", "BT-146 requires one applied net price amount.", "AFNOR-CARDINALITY-BT-146"));
                    }
                }
                else RequirePath(detailLines, ram + "SpecifiedLineTradeAgreement", ram + "NetPriceProductTradePrice", ram + "ChargeAmount", "BT-146");
                RequirePath(lines, ram + "SpecifiedTradeProduct", ram + "Name", null, "BT-153");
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
                var totals = root.Elements(cac + "LegalMonetaryTotal").ToArray();
                foreach (var (field, name) in new[] { ("BT-106", "LineExtensionAmount"), ("BT-109", "TaxExclusiveAmount"),
                    ("BT-112", "TaxInclusiveAmount"), ("BT-115", "PayableAmount") })
                    RequireDocumentField(totals.Elements(cbc + name), field);
                var lineName = root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine";
                var quantityName = root.Name.LocalName == "Invoice" ? cbc + "InvoicedQuantity" : cbc + "CreditedQuantity";
                var lines = root.Elements(lineName).ToArray();
                var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                var profile = profiles.Length == 1 && !profiles[0].HasElements ? profiles[0].Value : null;
                var extendedLines = profile == "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
                var knownLineProfile = extendedLines || profile == "urn:cen.eu:en16931:2017";
                if (knownLineProfile && lines.Length == 0)
                    issues.Add(new Issue("france-invoice-cardinality", "error", "This invoice profile requires at least one invoice line.", "AFNOR-CARDINALITY-BG-25"));
                var ids = root.Elements(cbc + "ID").Take(2).ToArray();
                if (extendedLines && (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)))
                    throw new InvalidDataException("Ambiguous invoice identifier for line subtypes.");
                var invoiceId = ids.Length == 1 ? ids[0].Value : null;
                string? Subtype(XElement line)
                {
                    var references = line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference")
                        .Where(reference => reference.Elements(cbc + "ID").Any(id => id.Value == invoiceId)).ToArray();
                    if (references.Any(reference => reference.Elements(cbc + "ID").Take(2).Count() != 1))
                        throw new InvalidDataException("Ambiguous line reference.");
                    var statuses = references.Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
                    if (statuses.Length > 1 || statuses.Any(status => status.HasElements || status.Value is not ("DETAIL" or "GROUP" or "INFORMATION")))
                        throw new InvalidDataException("Ambiguous line subtype.");
                    return statuses.SingleOrDefault()?.Value;
                }
                if (lines.Length > 0 && !knownLineProfile) complete = false;
                var detailLines = extendedLines ? lines.Where(line => Subtype(line) is null or "DETAIL").ToArray() :
                    knownLineProfile ? lines : [];
                RequireOne(lines, cbc + "ID", "BT-126");
                RequireOne(detailLines, quantityName, "BT-129");
                RequireUnit(lines.Elements(quantityName));
                RequireOne(detailLines, cbc + "LineExtensionAmount", "BT-131");
                RequirePath(detailLines, cac + "Price", cbc + "PriceAmount", null, "BT-146");
                RequirePath(lines, cac + "Item", cbc + "Name", null, "BT-153");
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
            if (!complete) issues.Add(new Issue("france-invoice-cardinality", "information", "A profile, price or tax breakdown cannot be identified unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            issues.Add(new Issue("france-invoice-cardinality", "information", "Invoice field cardinalities could not be checked."));
            return new(false, issues.AsReadOnly());
        }
    }
}
