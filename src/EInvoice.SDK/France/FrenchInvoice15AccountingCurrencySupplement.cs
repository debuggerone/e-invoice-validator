// Checks the French accounting-currency requirement for non-euro invoices.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated identification of the accounting-currency VAT total in the captured UBL invoice.</summary>
/// <param name="TaxTotalIndex">Zero-based position among header TaxTotal elements.</param>
public sealed record FrenchAccountingVat15Evidence(string InputSha256, int TaxTotalIndex, bool IsAccountingVatTotal)
{
    /// <summary>Additional independently authenticated classifications indexed among header TaxTotal elements.</summary>
    public IReadOnlyDictionary<int, bool>? AdditionalTaxTotals { get; init; }
}

/// <summary>Applies BR-FR-CO-12 to the accounting currency and VAT amount.</summary>
public static class FrenchInvoice15AccountingCurrencySupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml) => CheckWithEvidence(xml, null);

    /// <remarks>The caller independently authenticates the VAT classification; the hash and position bind it to the input.</remarks>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchAccountingVat15Evidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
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
            var tooManyCiiTotals = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(10001).ToArray();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(10001).ToArray();
                if (transactions.Length != 1 || settlements.Length != 1) return CheckAmbiguousCii(transactions, settlements, ram);
                currency = settlements.Elements(ram + "InvoiceCurrencyCode");
                accounting = settlements.Elements(ram + "TaxCurrencyCode");
                var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(10001).ToArray();
                ambiguousCiiTotals = totals.Length > 1;
                tooManyCiiTotals = totals.Length > 10000;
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
            var invoice = currency.Take(10001).ToArray();
            if (invoice.Length is 0 or > 10000 || invoice.Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value))) return Incomplete();
            if (invoice.All(c => c.Value == "EUR")) return evidence is null && invoice.Length == 1 ? new(true, []) : Incomplete();
            if (invoice.Any(c => c.Value == "EUR")) return Incomplete();
            var codes = accounting.Take(10001).ToArray();
            var taxAmounts = amounts.Take(10001).ToArray();
            var errors = new List<Issue>();
            var complete = invoice.Length == 1 && (evidence is null || ublTaxGroups is not null);
            if (codes.Length > 1 || codes.Any(e => e.HasElements)) complete = false;
            if (codes.Length <= 10000 && codes.All(e => !e.HasElements && e.Value != "EUR"))
                errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires EUR as its VAT accounting currency.", "BR-FR-CO-12"));

            // BT-111 is VAT in the accounting currency, not an arbitrary EUR
            // total for another tax. Assess it independently of BT-6.
            if (tooManyCiiTotals || taxAmounts.Length > 10000 || ublTaxGroups is { Length: > 10000 })
                complete = false;
            else if (ublTaxGroups is not null)
            {
                var unknownCurrency = ublTaxGroups.Where(group => group.Elements(cbc + "TaxAmount")
                    .Any(amount => string.IsNullOrWhiteSpace((string?)amount.Attribute("currencyID")))).ToArray();
                if (unknownCurrency.Length != 0) complete = false;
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
                var selected = FrenchInvoice15UblAccountingVat.TrySelect(xml, ublTaxGroups, euroGroups, "EUR", coreOnly, evidence, out var vat, out var evidenceComplete);
                if (!evidenceComplete) complete = false;
                if (!selected) complete = false;
                else if (vat is null && unknownCurrency.All(FrenchInvoice15UblAccountingVat.IsExplicitlyNonVat))
                    errors.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires a VAT total expressed in EUR.", "BR-FR-CO-12"));
                else if (vat is not null && !FrenchCdar15Supplement.ValidAmount(vat.Value)) complete = false;
            }
            else if (taxAmounts.Any(e => string.IsNullOrWhiteSpace((string?)e.Attribute("currencyID")))) complete = false;
            else
            {
                if (ambiguousCiiTotals) complete = false;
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

    private static FrenchInvoice15BusinessResult CheckAmbiguousCii(XElement[] transactions, XElement[] settlements, XNamespace ram)
    {
        if (transactions.Length is 0 or > 10000 || settlements.Length is 0 or > 10000 ||
            transactions.Any(t => !t.Elements(ram + "ApplicableHeaderTradeSettlement").Any())) return Incomplete();
        var examinedCurrencies = 0;
        foreach (var settlement in settlements)
        {
            var values = settlement.Elements(ram + "InvoiceCurrencyCode").Take(10001).ToArray();
            examinedCurrencies += values.Length;
            if (values.Length == 0 || examinedCurrencies > 10000 || values.Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value) || c.Value == "EUR"))
                return Incomplete();
        }
        var issues = new List<Issue>();
        var codes = settlements.Elements(ram + "TaxCurrencyCode").Take(10001).ToArray();
        if (codes.Length <= 10000 && codes.All(c => !c.HasElements && c.Value != "EUR"))
            issues.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires EUR as its VAT accounting currency.", "BR-FR-CO-12"));
        var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(10001).ToArray();
        var amounts = totals.Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
        if (totals.Length <= 10000 && amounts.Length <= 10000 &&
            amounts.All(a => !string.IsNullOrWhiteSpace((string?)a.Attribute("currencyID")) && (string?)a.Attribute("currencyID") != "EUR"))
            issues.Add(new Issue("france-invoice-1.5", "error", "A non-euro invoice requires a VAT total expressed in EUR.", "BR-FR-CO-12"));
        issues.Add(new Issue("france-invoice-1.5", "information", "The CII transaction or settlement is ambiguous."));
        return new(false, issues.AsReadOnly());
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The accounting-currency rule could not be established unambiguously.")]);
}
