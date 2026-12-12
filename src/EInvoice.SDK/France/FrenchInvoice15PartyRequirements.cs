// Checks selected mandatory French invoice party fields in CII and UBL.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected party fields; this does not replace full profile validation.</summary>
public static class FrenchInvoice15PartyRequirements
{
    /// <summary>Checks seller and buyer legal names and postal country codes.</summary>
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
            IEnumerable<XElement> sellerNames, buyerNames, sellerCountries, buyerCountries;
            bool sellerAmbiguous, buyerAmbiguous;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreement = transactions.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                var seller = agreement.Elements(ram + "SellerTradeParty").Take(2).ToArray();
                var buyer = agreement.Elements(ram + "BuyerTradeParty").Take(2).ToArray();
                sellerAmbiguous = transactions.Length > 1 || agreement.Length > 1 || seller.Length > 1;
                buyerAmbiguous = transactions.Length > 1 || agreement.Length > 1 || buyer.Length > 1;
                sellerNames = seller.SelectMany(p => p.Elements(ram + "Name"));
                buyerNames = buyer.SelectMany(p => p.Elements(ram + "Name"));
                sellerCountries = seller.SelectMany(p => p.Elements(ram + "PostalTradeAddress")).SelectMany(a => a.Elements(ram + "CountryID"));
                buyerCountries = buyer.SelectMany(p => p.Elements(ram + "PostalTradeAddress")).SelectMany(a => a.Elements(ram + "CountryID"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var sellerGroups = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                var buyerGroups = root.Elements(cac + "AccountingCustomerParty").Take(2).ToArray();
                var seller = sellerGroups.Elements(cac + "Party").Take(2).ToArray();
                var buyer = buyerGroups.Elements(cac + "Party").Take(2).ToArray();
                sellerAmbiguous = sellerGroups.Length > 1 || seller.Length > 1;
                buyerAmbiguous = buyerGroups.Length > 1 || buyer.Length > 1;
                sellerNames = seller.SelectMany(p => p.Elements(cac + "PartyLegalEntity")).SelectMany(p => p.Elements(cbc + "RegistrationName"));
                buyerNames = buyer.SelectMany(p => p.Elements(cac + "PartyLegalEntity")).SelectMany(p => p.Elements(cbc + "RegistrationName"));
                sellerCountries = seller.SelectMany(p => p.Elements(cac + "PostalAddress")).SelectMany(a => a.Elements(cac + "Country")).SelectMany(c => c.Elements(cbc + "IdentificationCode"));
                buyerCountries = buyer.SelectMany(p => p.Elements(cac + "PostalAddress")).SelectMany(a => a.Elements(cac + "Country")).SelectMany(c => c.Elements(cbc + "IdentificationCode"));
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = !sellerAmbiguous && !buyerAmbiguous;
            void Required(IEnumerable<XElement> fields, string rule, string message)
            {
                var values = fields.Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value))
                    issues.Add(new Issue("france-invoice-1.5", "error", message, rule));
            }
            if (!sellerAmbiguous)
            {
                Required(sellerNames, "BR-06", "The seller legal name is required.");
                Required(sellerCountries, "BR-09", "The seller postal country is required.");
            }
            if (!buyerAmbiguous)
            {
                Required(buyerNames, "BR-07", "The buyer legal name is required.");
                Required(buyerCountries, "BR-11", "The buyer postal country is required.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "A mandatory party field is ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Invoice party requirements could not be checked.")]);
        }
    }
}
