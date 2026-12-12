using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mandatory seller and buyer postal address groups in the published 1.4 invoice profiles.</summary>
public static class FrenchInvoice14PartyAddressSupplement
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
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is (basicWl or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] sellers, buyers;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreement = tx.Length == 1 ? tx[0].Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray() : [];
                if (tx.Length != 1 || agreement.Length > 1) return Incomplete();
                sellers = agreement.Elements(ram + "SellerTradeParty").Take(2).ToArray();
                buyers = agreement.Elements(ram + "BuyerTradeParty").Take(2).ToArray();
            }
            else
            {
                var supplier = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                var customer = root.Elements(cac + "AccountingCustomerParty").Take(2).ToArray();
                if (supplier.Length > 1 || customer.Length > 1) return Incomplete();
                sellers = supplier.Elements(cac + "Party").Take(2).ToArray();
                buyers = customer.Elements(cac + "Party").Take(2).ToArray();
            }
            var issues = new List<Issue>();
            var complete = true;
            void RequireAddress(XElement[] parties, string rule, string message)
            {
                if (parties.Length > 1) { complete = false; return; }
                var addresses = parties.Elements(isCii ? ram + "PostalTradeAddress" : cac + "PostalAddress").Take(2).ToArray();
                if (addresses.Length > 1) { complete = false; return; }
                if (addresses.Length == 0) issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
            RequireAddress(sellers, "BR-08", "A seller postal address is required.");
            // BASIC-WL does not require the buyer address under the 1.4 annex.
            if (profile != basicWl) RequireAddress(buyers, "BR-10", "A buyer postal address is required.");
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "A postal address group is ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice postal address groups could not be assessed unambiguously.")]);
}
