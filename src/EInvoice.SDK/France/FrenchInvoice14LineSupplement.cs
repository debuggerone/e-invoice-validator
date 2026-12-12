using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 invoice line, line identifier and item name presence.</summary>
public static class FrenchInvoice14LineSupplement
{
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
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            // Published 1.4 excludes BASIC-WL and BASIC from BR-16/21/25.
            if (isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic")) return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")) return Incomplete();
            XElement[] lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length > 1) return Incomplete();
                lines = tx.Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            if (lines.Length == 0) issues.Add(new Issue("france-invoice-1.4", "error", "At least one invoice line is required.", "BR-16"));
            foreach (var line in lines)
            {
                void Require(XElement[] parents, XName field, string rule, string message)
                {
                    var fields = parents.Elements(field).Take(2).ToArray();
                    if (parents.Length > 1 || fields.Length > 1 || fields.Any(value => value.HasElements)) { complete = false; return; }
                    if (fields.Length != 0 && !string.IsNullOrWhiteSpace(fields[0].Value)) return;
                    if (issues.Count >= 1000) { complete = false; return; }
                    var location = (IXmlLineInfo)line;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                var idParents = isCii ? line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [line];
                var products = line.Elements(isCii ? ram + "SpecifiedTradeProduct" : cac + "Item").Take(2).ToArray();
                Require(idParents, isCii ? ram + "LineID" : cbc + "ID", "BR-21", "An invoice line requires an identifier.");
                Require(products, isCii ? ram + "Name" : cbc + "Name", "BR-25", "An invoice line requires an item name.");
                const string en = "urn:cen.eu:en16931:2017";
                const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
                const string fxExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
                // The selected CII and UBL code lists share these values;
                // Factur-X EN16931's narrower list is also checked by its
                // authenticated official baseline.
                var categoryCodes = isCii
                    ? line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "ApplicableTradeTax").Elements(ram + "CategoryCode").Take(10001).ToArray()
                    : products.Elements(cac + "ClassifiedTaxCategory").Elements(cbc + "ID").Take(10001).ToArray();
                if (categoryCodes.Length > 10000) complete = false;
                foreach (var categoryCode in categoryCodes.Take(10000))
                {
                    if (categoryCode.HasElements) { complete = false; continue; }
                    var value = categoryCode.Value.Trim(' ', '\t', '\r', '\n');
                    if (profile == fxExtended && value.Length == 0) continue;
                    if (value is not ("AE" or "L" or "M" or "E" or "S" or "Z" or "G" or "O" or "K" or "B"))
                    {
                        if (issues.Count >= 1000) complete = false;
                        else issues.Add(new Issue("france-invoice-1.4", "error", "An invoice-line tax category is outside the applicable published code list.", profile == fxExtended ? "FX-SCH-A-001128" : "BR-CL-18"));
                    }
                }
                bool? calculating = profile == en ? true : null;
                if (profile is ctc or fxExtended && isCii)
                {
                    var statuses = idParents.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    if (idParents.Length > 1 || statuses.Length > 1 || statuses.Any(status => status.HasElements)) calculating = null;
                    else if (statuses.Length == 0 || statuses[0].Value == "DETAIL") calculating = true;
                    else if (statuses[0].Value is "GROUP" or "INFORMATION") calculating = false;
                }
                else if (profile == ctc && !isCii)
                {
                    // In the published UBL assertion, subtype belongs to a billing
                    // reference whose invoice ID equals the current invoice ID.
                    var documentIds = root.Elements(cbc + "ID").Take(2).ToArray();
                    var references = line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference").Take(10001).ToArray();
                    if (documentIds.Length == 1 && !documentIds[0].HasElements && !string.IsNullOrWhiteSpace(documentIds[0].Value) && references.Length <= 10000)
                    {
                        var matched = new List<XElement>();
                        var unknownReference = false;
                        foreach (var reference in references)
                        {
                            var referenceIds = reference.Elements(cbc + "ID").Take(2).ToArray();
                            if (referenceIds.Length != 1 || referenceIds[0].HasElements || string.IsNullOrWhiteSpace(referenceIds[0].Value)) { unknownReference = true; continue; }
                            if (referenceIds[0].Value == documentIds[0].Value) matched.Add(reference);
                        }
                        if (!unknownReference && matched.Count == 0) calculating = true;
                        else if (!unknownReference && matched.Count == 1)
                        {
                            var statuses = matched[0].Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
                            if (statuses.Length == 1 && !statuses[0].HasElements)
                            {
                                if (statuses[0].Value == "DETAIL") calculating = true;
                                else if (statuses[0].Value is "GROUP" or "INFORMATION") calculating = false;
                            }
                        }
                    }
                }
                if (profile is en or ctc or fxExtended && calculating is null) complete = false;
                if (calculating == true)
                {
                    var taxParents = isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray() : products;
                    if (taxParents.Length > 1) complete = false;
                    else
                    {
                        var taxes = taxParents.Elements(isCii ? ram + "ApplicableTradeTax" : cac + "ClassifiedTaxCategory").Take(10001).ToArray();
                        var foundCategory = false;
                        var foundExactVat = false;
                        var unknownTax = taxes.Length > 10000;
                        foreach (var tax in taxes.Take(10000))
                        {
                            if (profile == fxExtended && tax.Elements(ram + "TypeCode").Any(code => !code.HasElements && code.Value == "VAT")) foundExactVat = true;
                            if (!FrenchInvoice14VatScheme.TryClassify(tax, isCii, out var isVat)) { unknownTax = true; continue; }
                            if (!isVat) continue;
                            var codes = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                            if (codes.Length > 1 || codes.Any(code => code.HasElements)) { unknownTax = true; continue; }
                            if (codes.Length == 1 && !string.IsNullOrWhiteSpace(codes[0].Value)) foundCategory = true;
                        }
                        var missingRequiredCategory = !foundCategory || (profile == fxExtended && !foundExactVat);
                        if (missingRequiredCategory && unknownTax) complete = false;
                        else if (missingRequiredCategory)
                        {
                            if (issues.Count >= 1000) complete = false;
                            else issues.Add(new Issue("france-invoice-1.4", "error", "An invoice line requires an item VAT category code.", profile == ctc ? "BR-FREXT-CO-04" : profile == fxExtended ? "BR-FXEXT-CO-04" : "BR-CO-04"));
                        }
                    }
                }
                if (profile == en || (profile is ctc or fxExtended && calculating == true))
                {
                    // The published CII and UBL CTC packages name these rules differently.
                    var rulePrefix = profile == en ? "BR-" : profile == fxExtended ? "BR-FXEXT-BR-" : isCii ? "BR-FREXT-BR-" : "BR-FREXT-";
                    var deliveries = isCii ? line.Elements(ram + "SpecifiedLineTradeDelivery").Take(2).ToArray() : [line];
                    var quantityName = isCii ? ram + "BilledQuantity" : cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity");
                    Require(deliveries, quantityName, rulePrefix + "22", "An invoice line requires an invoiced quantity.");
                    var quantities = deliveries.Elements(quantityName).Take(2).ToArray();
                    if (deliveries.Length > 1 || quantities.Length > 1 || quantities.Any(quantity => quantity.HasElements)) complete = false;
                    else if (quantities.Length == 0 || string.IsNullOrWhiteSpace((string?)quantities[0].Attribute("unitCode")))
                    {
                        if (issues.Count >= 1000) complete = false;
                        else issues.Add(new Issue("france-invoice-1.4", "error", "An invoice line quantity requires a unit code.", rulePrefix + "23"));
                    }
                    var settlements = isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray() : [line];
                    var sums = isCii ? settlements.Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() : settlements;
                    if (settlements.Length > 1) complete = false;
                    else Require(sums, isCii ? ram + "LineTotalAmount" : cbc + "LineExtensionAmount", rulePrefix + "24", "An invoice line requires a net amount.");
                    var agreements = isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray() : [line];
                    var prices = agreements.Elements(isCii ? ram + "NetPriceProductTradePrice" : cac + "Price").Take(2).ToArray();
                    if (agreements.Length > 1) complete = false;
                    else Require(prices, isCii ? ram + "ChargeAmount" : cbc + "PriceAmount", rulePrefix + "26", "An invoice line requires an item net price.");
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some invoice line fields could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice lines could not be assessed unambiguously.")]);
}
