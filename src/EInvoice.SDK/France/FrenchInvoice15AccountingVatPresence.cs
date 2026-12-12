// Checks the presence of the VAT accounting-currency total in the selected French profile.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-53 for supported invoice profiles and mapped UBL/CII accounting totals.</summary>
public static class FrenchInvoice15AccountingVatPresence
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml) => CheckWithEvidence(xml, null);

    /// <summary>Uses invoice-bound UBL accounting-total classifications where their tax type is unresolved.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchAccountingVat15Evidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
            xml = (byte[])xml.Clone();
            var detected = ProfileDetection.Detect(xml, FrenchBoundedXml.Limits);
            if (detected.Identity is not { } identity) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
            const string extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            if (identity.Syntax == InvoiceSyntax.CrossIndustryInvoice && identity.SpecificationId == "urn:factur-x.eu:1p0:minimum") return evidence is null ? new(true, []) : Incomplete();
            var supported = identity.Syntax == InvoiceSyntax.CrossIndustryInvoice
                ? identity.SpecificationId is "urn:factur-x.eu:1p0:basicwl" or basic or en or ctc or extended
                : identity.Syntax is (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && identity.SpecificationId is (en or ctc);
            if (!supported) return Incomplete();
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XElement[] currencies, accounting, amounts, groups;
            if (identity.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (transactions.Length != 1 || settlements.Length != 1) return Incomplete();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                accounting = settlements.Elements(ram + "TaxCurrencyCode").Take(2).ToArray();
                var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                if (totals.Length > 1) return Incomplete();
                amounts = totals.Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
                groups = [];
            }
            else
            {
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                accounting = root.Elements(cbc + "TaxCurrencyCode").Take(2).ToArray();
                groups = root.Elements(cac + "TaxTotal").Take(10001).ToArray();
                amounts = groups.Elements(cbc + "TaxAmount").Take(10001).ToArray();
            }
            if (accounting.Length == 0) return evidence is null ? new(true, []) : Incomplete();
            if (accounting.Length != 1 || accounting[0].HasElements || string.IsNullOrWhiteSpace(accounting[0].Value) ||
                currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
                amounts.Length > 10000 || groups.Length > 10000) return Incomplete();
            var selected = accounting[0].Value;
            // BT-110 and BT-111 cannot be distinguished reliably by currency if
            // BT-5 and BT-6 agree; historical CII and UBL assertions also differ.
            if (selected == currencies[0].Value) return Incomplete();
            if (amounts.Any(amount => string.IsNullOrWhiteSpace((string?)amount.Attribute("currencyID")))) return Incomplete();
            XElement? vat;
            var evidenceComplete = evidence is null;
            if (identity.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                var matching = amounts.Where(amount => (string?)amount.Attribute("currencyID") == selected).Take(2).ToArray();
                if (matching.Length > 1 || matching.Any(amount => amount.HasElements)) return Incomplete();
                vat = matching.SingleOrDefault();
            }
            else
            {
                var matchingGroups = groups.Where(group => group.Elements(cbc + "TaxAmount")
                    .Any(amount => (string?)amount.Attribute("currencyID") == selected)).ToArray();
                var coreOnly = identity.SpecificationId == en;
                if (!FrenchInvoice15UblAccountingVat.TrySelect(xml, groups, matchingGroups, selected, coreOnly, evidence, out vat, out evidenceComplete)) return Incomplete();
            }
            if (vat is null)
            {
                var error = new Issue("france-invoice-1.5", "error", "The declared VAT accounting currency requires a VAT total in that currency.", "BR-53");
                return evidenceComplete ? new(true, [error]) : new(false, [error,
                    new Issue("france-invoice-1.5", "information", "The supplied accounting VAT evidence could not be applied completely.")]);
            }
            return FrenchCdar15Supplement.ValidAmount(vat.Value) && evidenceComplete ? new(true, []) : Incomplete();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.5", "information", "The accounting-currency VAT total could not be selected unambiguously.", "BR-53")]);
}
