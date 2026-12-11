// Checks the invoice's VAT due-date code against independently supplied seller context.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the VAT-on-debits requirement for a service invoice.</summary>
public static class FrenchVatDebitOption15Supplement
{
    /// <summary>Uses externally established service and seller-option facts with the exact invoice XML.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? isServiceSupply, bool? sellerOptedVatOnDebits)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (isServiceSupply == false || sellerOptedVatOnDebits == false) return new(true, []);
        if (isServiceSupply is null || sellerOptedVatOnDebits is null)
            return new(false, [new Issue("france-vat-debits", "information", "Service and seller VAT-option context is required.", "BR-FR-MAP-03")]);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> elements;
            string[] permitted;
            var unknownTax = false;
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (isCii)
            {
                var taxes = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "ApplicableTradeTax").Take(1001).ToArray();
                if (taxes.Length > 1000) return new(false, [new Issue("france-vat-debits", "information", "Too many VAT tax groups.", "BR-FR-MAP-03")]);
                var identifiedVat = new List<XElement>();
                foreach (var tax in taxes)
                {
                    var types = tax.Elements(ram + "TypeCode").Take(2).ToArray();
                    if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) { unknownTax = true; continue; }
                    if (types[0].Value == "VAT") identifiedVat.Add(tax);
                }
                elements = identifiedVat.Elements(ram + "DueDateTypeCode");
                permitted = ["5", "29"];
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                elements = root.Elements(cac + "InvoicePeriod").Elements(cbc + "DescriptionCode");
                permitted = ["3", "35"];
            }
            else return new(false, [new Issue("france-vat-debits", "information", "The invoice syntax could not be established.")]);
            var fields = elements.Take(1001).ToArray();
            if (fields.Length > 1000 || fields.Any(field => field.HasElements))
                return new(false, [new Issue("france-vat-debits", "information", "VAT due-date codes are ambiguous.")]);
            var codes = fields.Select(field => field.Value).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
            var issues = new List<Issue>();
            if (codes.Any(code => !permitted.Contains(code, StringComparer.Ordinal)) || (codes.Length == 0 && !unknownTax))
                issues.Add(new Issue("france-vat-debits", "error", "A service invoice from a seller using VAT on debits requires the corresponding VAT due-date code.", "BR-FR-MAP-03"));
            // CII repeats BT-8 in VAT groups; 5 and 29 are both debit
            // eligibility dates and both map to 5 in the reporting flow.
            var ambiguous = unknownTax || (!isCii && codes.Length > 1);
            if (ambiguous) issues.Add(new Issue("france-vat-debits", "information", "A VAT due-date code or tax type remains ambiguous.", "BR-FR-MAP-03"));
            return new(!ambiguous, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-vat-debits", "information", "The VAT due-date code could not be checked.")]);
        }
    }
}
