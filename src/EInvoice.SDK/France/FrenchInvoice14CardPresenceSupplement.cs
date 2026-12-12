using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected published 1.4 payment card account-number requirements (BR-51).</summary>
public static class FrenchInvoice14CardPresenceSupplement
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
            // Published 1.4 limits BR-51 to the extended profiles.
            if (profile == "urn:cen.eu:en16931:2017" || (isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic"))) return new(true, []);
            if (profile != "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr" &&
                !(isCii && profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended")) return Incomplete();
            XElement[] cards;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length > 1 || settlements.Length > 1) return Incomplete();
                cards = settlements.Elements(ram + "SpecifiedTradeSettlementPaymentMeans").Elements(ram + "ApplicableTradeSettlementFinancialCard").Take(10001).ToArray();
            }
            else cards = root.Elements(cac + "PaymentMeans").Elements(cac + "CardAccount").Take(10001).ToArray();
            if (cards.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var card in cards)
            {
                var ids = card.Elements(isCii ? ram + "ID" : cbc + "PrimaryAccountNumberID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { complete = false; continue; }
                // The mapped identifier is required even if another card field is supplied.
                if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value))
                {
                    if (issues.Count >= 1000) { complete = false; break; }
                    var location = (IXmlLineInfo)card;
                    issues.Add(new Issue("france-invoice-1.4", "error", "Payment card information requires an account number suffix.", "BR-51")
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                    continue;
                }
                // The annex describes a 4–6 digit suffix, while historical syntax
                // assertions permit up to ten characters. Do not guess for masks.
                var value = ids[0].Value;
                if (value.Length is < 4 or > 6 || value.Any(c => c is < '0' or > '9') || (!isCii && card.Elements(cbc + "NetworkID").Any())) complete = false;
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some payment card details require further interpretation."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Payment card information could not be assessed unambiguously.")]);
}
