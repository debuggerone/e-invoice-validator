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
            XElement[]? ublTaxGroups = null;
            var ambiguousCiiTotals = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (transactions.Length != 1 || settlements.Length != 1) return Incomplete();
                currency = settlements.Elements(ram + "InvoiceCurrencyCode");
                accounting = settlements.Elements(ram + "TaxCurrencyCode");
                var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                ambiguousCiiTotals = totals.Length > 1;
                amounts = totals.Elements(ram + "TaxTotalAmount");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                currency = root.Elements(cbc + "DocumentCurrencyCode");
                accounting = root.Elements(cbc + "TaxCurrencyCode");
                ublTaxGroups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                amounts = ublTaxGroups.Elements(cbc + "TaxAmount");
            }
            else return Incomplete();
            var invoice = currency.Take(2).ToArray();
            if (invoice.Length != 1 || invoice[0].HasElements || string.IsNullOrWhiteSpace(invoice[0].Value)) return Incomplete();
            if (invoice[0].Value == "EUR") return new(true, []);
            var codes = accounting.Take(2).ToArray();
            var taxAmounts = amounts.Take(10001).ToArray();
            var errors = new List<Issue>();
            var complete = true;
            if (codes.Length > 1 || codes.Any(e => e.HasElements)) complete = false;
            else if (codes.Length == 0 || codes[0].Value != "EUR")
                errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires EUR as its VAT accounting currency.", "BR-FR-CO-12"));

            // BT-111 is VAT in the accounting currency, not an arbitrary EUR
            // total for another tax. Assess it independently of BT-6.
            if (ambiguousCiiTotals || taxAmounts.Length > 10000 || ublTaxGroups is { Length: > 10000 } ||
                taxAmounts.Any(e => string.IsNullOrWhiteSpace((string?)e.Attribute("currencyID"))))
                complete = false;
            else if (ublTaxGroups is not null)
            {
                // Other-currency totals cannot be BT-111. Their value syntax is
                // checked elsewhere and must not hide an independently identified
                // EUR VAT total or a missing EUR VAT total.
                var euroGroups = ublTaxGroups.Where(group => group.Elements(cbc + "TaxAmount")
                    .Any(amount => (string?)amount.Attribute("currencyID") == "EUR")).ToArray();
                // Only the EN 16931 core-only profile identifies a lone
                // unclassified accounting-currency total as VAT by its path.
                // Extended profiles can also contain other taxes.
                var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                var coreOnly = profiles.Length == 1 && !profiles[0].HasElements && profiles[0].Value == "urn:cen.eu:en16931:2017";
                if (!FrenchInvoice15UblVatTotal.TrySelect(euroGroups, "EUR", coreOnly, out var vat)) complete = false;
                else if (vat is null)
                    errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires a VAT total expressed in EUR.", "BR-FR-CO-12"));
                else if (!FrenchCdar15Supplement.ValidAmount(vat.Value)) complete = false;
            }
            else
            {
                var euros = taxAmounts.Where(e => (string?)e.Attribute("currencyID") == "EUR").ToArray();
                if (euros.Length == 0)
                    errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires a VAT total expressed in EUR.", "BR-FR-CO-12"));
                else if (euros.Length > 1 || euros[0].HasElements || !FrenchCdar15Supplement.ValidAmount(euros[0].Value)) complete = false;
            }
            if (!complete) errors.Add(new Issue("france-invoice-1.5", "information", "The accounting currency or EUR VAT total could not be established unambiguously."));
            return new(complete, errors.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The accounting-currency rule could not be established unambiguously.")]);
}
