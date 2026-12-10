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
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var agreement = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "ApplicableHeaderTradeAgreement"));
                var seller = agreement.SelectMany(a => a.Elements(ram + "SellerTradeParty"));
                var buyer = agreement.SelectMany(a => a.Elements(ram + "BuyerTradeParty"));
                sellerNames = seller.SelectMany(p => p.Elements(ram + "Name"));
                buyerNames = buyer.SelectMany(p => p.Elements(ram + "Name"));
                sellerCountries = seller.SelectMany(p => p.Elements(ram + "PostalTradeAddress")).SelectMany(a => a.Elements(ram + "CountryID"));
                buyerCountries = buyer.SelectMany(p => p.Elements(ram + "PostalTradeAddress")).SelectMany(a => a.Elements(ram + "CountryID"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var seller = root.Elements(cac + "AccountingSupplierParty").SelectMany(p => p.Elements(cac + "Party"));
                var buyer = root.Elements(cac + "AccountingCustomerParty").SelectMany(p => p.Elements(cac + "Party"));
                sellerNames = seller.SelectMany(p => p.Elements(cac + "PartyLegalEntity")).SelectMany(p => p.Elements(cbc + "RegistrationName"));
                buyerNames = buyer.SelectMany(p => p.Elements(cac + "PartyLegalEntity")).SelectMany(p => p.Elements(cbc + "RegistrationName"));
                sellerCountries = seller.SelectMany(p => p.Elements(cac + "PostalAddress")).SelectMany(a => a.Elements(cac + "Country")).SelectMany(c => c.Elements(cbc + "IdentificationCode"));
                buyerCountries = buyer.SelectMany(p => p.Elements(cac + "PostalAddress")).SelectMany(a => a.Elements(cac + "Country")).SelectMany(c => c.Elements(cbc + "IdentificationCode"));
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = true;
            void Required(IEnumerable<XElement> fields, string rule, string message)
            {
                var values = fields.Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value))
                    issues.Add(new Issue("france-invoice-1.5", "error", message, rule));
            }
            Required(sellerNames, "BR-06", "The seller legal name is required.");
            Required(buyerNames, "BR-07", "The buyer legal name is required.");
            Required(sellerCountries, "BR-09", "The seller postal country is required.");
            Required(buyerCountries, "BR-11", "The buyer postal country is required.");
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "A mandatory party field is ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Invoice party requirements could not be checked.")]);
        }
    }
}
