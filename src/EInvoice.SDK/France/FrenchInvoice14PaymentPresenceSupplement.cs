using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 payment instruction and transfer account presence.</summary>
public static class FrenchInvoice14PaymentPresenceSupplement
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
            // These published 1.4 rules do not apply to BASIC-WL.
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] instructions;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length > 1 || settlements.Length > 1) return Incomplete();
                instructions = settlements.Elements(ram + "SpecifiedTradeSettlementPaymentMeans").Take(10001).ToArray();
            }
            else instructions = root.Elements(cac + "PaymentMeans").Take(10001).ToArray();
            if (instructions.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var instruction in instructions)
            {
                void Add(string rule, string message)
                {
                    if (issues.Count >= 1000) { complete = false; return; }
                    var location = (IXmlLineInfo)instruction;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                var codes = instruction.Elements(isCii ? ram + "TypeCode" : cbc + "PaymentMeansCode").Take(2).ToArray();
                if (codes.Length > 1 || codes.Any(code => code.HasElements)) { complete = false; continue; }
                if (codes.Length == 0 || string.IsNullOrWhiteSpace(codes[0].Value)) { Add("BR-49", "A payment instruction requires a payment means code."); continue; }
                if (codes[0].Value.Trim() is not ("30" or "58")) continue;
                var accounts = instruction.Elements(isCii ? ram + "PayeePartyCreditorFinancialAccount" : cac + "PayeeFinancialAccount").Take(10001).ToArray();
                if (accounts.Length > 10000) { complete = false; continue; }
                var unknown = false;
                var found = false;
                foreach (var account in accounts)
                {
                    var ids = account.Elements().Where(e => isCii ? e.Name == ram + "IBANID" || e.Name == ram + "ProprietaryID" : e.Name == cbc + "ID").Take(3).ToArray();
                    if (ids.Any(id => id.HasElements) || (!isCii && ids.Length > 1) || (isCii && (ids.Count(id => id.Name == ram + "IBANID") > 1 || ids.Count(id => id.Name == ram + "ProprietaryID") > 1))) { unknown = true; continue; }
                    if (ids.Any(id => !string.IsNullOrWhiteSpace(id.Value))) found = true;
                    else Add("BR-50", "A credit transfer account requires an identifier.");
                }
                if (unknown) complete = false;
                if (!found && !unknown) Add("BR-61", "This credit transfer requires a payment account identifier.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some payment instructions could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Payment instructions could not be assessed unambiguously.")]);
}
