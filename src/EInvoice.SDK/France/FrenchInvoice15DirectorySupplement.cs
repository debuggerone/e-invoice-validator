// Checks French seller and buyer SIREN requirements using caller-supplied directory evidence.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-10/11; directory evidence must be authenticated by the caller.</summary>
public static class FrenchInvoice15DirectorySupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? sellerRegistered, bool? buyerRegistered, bool? processedAsB2B,
        bool checkSeller = true, bool checkBuyer = true)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XElement? seller, buyer;
            bool ciiDocument, b2bNote;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                ciiDocument = true;
                var agreement = root.Element(cii + "SupplyChainTradeTransaction")?.Element(ram + "ApplicableHeaderTradeAgreement");
                seller = agreement?.Element(ram + "SellerTradeParty");
                buyer = agreement?.Element(ram + "BuyerTradeParty");
                b2bNote = (root.Element(cii + "ExchangedDocument")?.Elements(ram + "IncludedNote") ?? [])
                    .Any(n => (string?)n.Element(ram + "SubjectCode") == "BAR" && (string?)n.Element(ram + "Content") == "B2B");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                ciiDocument = false;
                seller = root.Element(cac + "AccountingSupplierParty")?.Element(cac + "Party");
                buyer = root.Element(cac + "AccountingCustomerParty")?.Element(cac + "Party");
                b2bNote = root.Elements(cbc + "Note").Any(n => n.Value == "#BAR#B2B");
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = true;
            void CheckParty(XElement? party, bool? registered, string rule)
            {
                var ids = (ciiDocument
                    ? party?.Elements(ram + "SpecifiedLegalOrganization").SelectMany(x => x.Elements(ram + "ID")) ?? []
                    : party?.Elements(cac + "PartyLegalEntity").SelectMany(x => x.Elements(cbc + "CompanyID")) ?? []).Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(x => x.HasElements)) { complete = false; return; }
                if (ids.Length == 0 || (string?)ids[0].Attribute("schemeID") != "0002" || ids[0].Value.Length != 9 || ids[0].Value.Any(c => c is < '0' or > '9'))
                {
                    issues.Add(new Issue("france-invoice-1.5", "error", "A nine-digit legal SIREN is required.", rule));
                    return;
                }
                if (registered is null) { complete = false; return; }
                if (registered == false) issues.Add(new Issue("france-invoice-1.5", "error", "The supplied directory evidence does not establish an active SIREN.", rule));
            }
            if (checkSeller) CheckParty(seller, sellerRegistered, "BR-FR-10");
            if (checkBuyer)
            {
                if (b2bNote || processedAsB2B == true) CheckParty(buyer, buyerRegistered, "BR-FR-11");
                else if (processedAsB2B is null) complete = false;
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "information", "Directory requirements could not be established.")]);
        }
    }
}
