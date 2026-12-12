using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected published 1.4 accounting-currency VAT-total presence (BR-53).</summary>
public static class FrenchInvoice14AccountingVatPresence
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
            // Published 1.4 excludes BASIC-WL from BR-53.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] accounting, amounts;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length > 1 || settlements.Length > 1) return Incomplete();
                accounting = settlements.Elements(ram + "TaxCurrencyCode").Take(2).ToArray();
                var totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                if (totals.Length > 1) return Incomplete();
                amounts = totals.Elements(ram + "TaxTotalAmount").Take(10001).ToArray();
            }
            else
            {
                accounting = root.Elements(cbc + "TaxCurrencyCode").Take(2).ToArray();
                amounts = root.Elements(cac + "TaxTotal").Elements(cbc + "TaxAmount").Take(10001).ToArray();
            }
            if (accounting.Length == 0) return new(true, []);
            if (accounting.Length > 1 || accounting[0].HasElements || string.IsNullOrWhiteSpace(accounting[0].Value) || amounts.Length > 10000) return Incomplete();
            // Without a tax total at all, BT-111 is definitely absent even if its
            // tax type or currency cannot otherwise be classified.
            if (amounts.Length == 0) return Missing();
            if (amounts.Any(a => a.HasElements || string.IsNullOrWhiteSpace((string?)a.Attribute("currencyID")))) return Incomplete();
            if (amounts.All(a => (string?)a.Attribute("currencyID") != accounting[0].Value)) return Missing();
            // A matching UBL tax total can be a non-VAT tax; same-currency BT-110
            // and BT-111 can also be indistinguishable without additional facts.
            return Incomplete();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Missing() => new(true,
        [new Issue("france-invoice-1.4", "error", "The declared VAT accounting currency requires a VAT total in that currency.", "BR-53")]);
    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.4", "information", "The accounting-currency VAT total could not be assessed unambiguously.")]);
}
