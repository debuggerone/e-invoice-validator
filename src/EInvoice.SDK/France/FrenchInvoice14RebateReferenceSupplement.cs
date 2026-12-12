using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 contract and billing-period presence for type 262 (BR-FR-CO-03).</summary>
public static class FrenchInvoice14RebateReferenceSupplement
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
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            var types = isCii ? root.Elements(cii + "ExchangedDocument").Elements(ram + "TypeCode").Take(2).ToArray() : root.Elements(cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return Incomplete();
            if (types[0].Value != "262") return new(true, []);
            XElement[] contracts, periods;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreements = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || agreements.Length > 1 || settlements.Length > 1) return Incomplete();
                contracts = agreements.Elements(ram + "ContractReferencedDocument").Take(10001).ToArray();
                periods = settlements.Elements(ram + "BillingSpecifiedPeriod").Take(2).ToArray();
            }
            else
            {
                contracts = root.Elements(cac + "ContractDocumentReference").Take(10001).ToArray();
                periods = root.Elements(cac + "InvoicePeriod").Take(2).ToArray();
            }
            if (contracts.Length > 10000 || periods.Length > 1) return Incomplete();
            var contractFound = false;
            var contractUnknown = false;
            foreach (var contract in contracts)
            {
                var ids = contract.Elements(isCii ? ram + "IssuerAssignedID" : cbc + "ID").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(id => id.HasElements)) { contractUnknown = true; continue; }
                if (ids.Length == 1 && !string.IsNullOrWhiteSpace(ids[0].Value)) contractFound = true;
            }
            var periodUnknown = !isCii && periods.Length == 1 &&
                !periods[0].Elements(cbc + "StartDate").Any() && !periods[0].Elements(cbc + "EndDate").Any() && periods[0].Elements(cbc + "DescriptionCode").Any();
            var issues = new List<Issue>();
            if (!contractFound && !contractUnknown) issues.Add(new Issue("france-invoice-1.4", "error", "A global rebate credit requires a contract reference.", "BR-FR-CO-03"));
            if (periods.Length == 0) issues.Add(new Issue("france-invoice-1.4", "error", "A global rebate credit requires a billing period.", "BR-FR-CO-03"));
            var complete = (contractFound || !contractUnknown) && !periodUnknown;
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "A global rebate reference could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Global rebate references could not be assessed unambiguously.")]);
}
