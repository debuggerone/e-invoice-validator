// Checks the French accounting-currency requirement for non-euro invoices.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Applies BR-FR-CO-12 to the accounting currency and VAT amount.</summary>
public static class FrenchInvoice15AccountingCurrencySupplement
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
            IEnumerable<XElement> currency, accounting, amounts;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var settlement = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement");
                currency = settlement.Elements(ram + "InvoiceCurrencyCode");
                accounting = settlement.Elements(ram + "TaxCurrencyCode");
                amounts = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "TaxTotalAmount");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                currency = root.Elements(cbc + "DocumentCurrencyCode");
                accounting = root.Elements(cbc + "TaxCurrencyCode");
                amounts = root.Elements(cac + "TaxTotal").Elements(cbc + "TaxAmount");
            }
            else return Incomplete();
            var invoice = currency.Take(2).ToArray();
            if (invoice.Length != 1 || invoice[0].HasElements || string.IsNullOrWhiteSpace(invoice[0].Value)) return Incomplete();
            if (invoice[0].Value == "EUR") return new(true, []);
            var codes = accounting.Take(2).ToArray();
            var taxAmounts = amounts.Take(10001).ToArray();
            if (codes.Length > 1 || codes.Any(e => e.HasElements) || taxAmounts.Length > 10000 || taxAmounts.Any(e => e.HasElements)) return Incomplete();
            var errors = new List<Issue>();
            if (codes.Length == 0 || codes[0].Value != "EUR")
                errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires EUR as its VAT accounting currency.", "BR-FR-CO-12"));
            var euros = taxAmounts.Where(e => (string?)e.Attribute("currencyID") == "EUR").ToArray();
            if (euros.Length == 0)
                errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires a VAT total expressed in EUR.", "BR-FR-CO-12"));
            else if (euros.Length > 1 || !FrenchCdar15Supplement.ValidAmount(euros[0].Value))
                return new(false, errors.Append(new Issue("france-invoice-1.5", "information", "The EUR VAT total could not be established unambiguously.")).ToArray());
            return new(true, errors.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The accounting-currency rule could not be established unambiguously.")]);
}
