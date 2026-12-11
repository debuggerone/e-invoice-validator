// Checks French B2B electronic routing against the appropriate party's SIREN.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-21/22 with the caller's processing context when it is not in the document.</summary>
public static class FrenchInvoice15RoutingSupplement
{
    private static readonly HashSet<string> SelfBillingTypes = new(StringComparer.Ordinal) { "389", "501", "500", "471", "473", "261", "502" };

    /// <summary>Checks that buyer and seller addresses are present when lifecycle statuses are expected.</summary>
    public static FrenchInvoice15BusinessResult CheckLifecycleAddresses(byte[] xml, bool? expectsLifecycleStatuses)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (expectsLifecycleStatuses is null) return Incomplete();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> sellerAddresses, buyerAddresses;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var agreement = root.Element(cii + "SupplyChainTradeTransaction")?.Element(ram + "ApplicableHeaderTradeAgreement");
                sellerAddresses = agreement?.Element(ram + "SellerTradeParty")?.Elements(ram + "URIUniversalCommunication").SelectMany(x => x.Elements(ram + "URIID")) ?? [];
                buyerAddresses = agreement?.Element(ram + "BuyerTradeParty")?.Elements(ram + "URIUniversalCommunication").SelectMany(x => x.Elements(ram + "URIID")) ?? [];
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                sellerAddresses = root.Element(cac + "AccountingSupplierParty")?.Element(cac + "Party")?.Elements(cbc + "EndpointID") ?? [];
                buyerAddresses = root.Element(cac + "AccountingCustomerParty")?.Element(cac + "Party")?.Elements(cbc + "EndpointID") ?? [];
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var seller = sellerAddresses.Take(2).ToArray();
            var buyer = buyerAddresses.Take(2).ToArray();
            if (expectsLifecycleStatuses == false) return new(true, []);
            var sellerAmbiguous = seller.Length > 1 || seller.Any(x => x.HasElements);
            var buyerAmbiguous = buyer.Length > 1 || buyer.Any(x => x.HasElements);
            var issues = new List<Issue>();
            if (!buyerAmbiguous && (buyer.Length == 0 || string.IsNullOrWhiteSpace(buyer[0].Value)))
                issues.Add(new Issue("france-invoice-1.5", "error", "Buyer electronic address is required for lifecycle statuses.", "BR-FR-12"));
            if (!sellerAmbiguous && (seller.Length == 0 || string.IsNullOrWhiteSpace(seller[0].Value)))
                issues.Add(new Issue("france-invoice-1.5", "error", "Seller electronic address is required for lifecycle statuses.", "BR-FR-13"));
            if (buyerAmbiguous || sellerAmbiguous)
                issues.Add(new Issue("france-invoice-1.5", "information", "A lifecycle address is ambiguous."));
            return new(!buyerAmbiguous && !sellerAmbiguous, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? processedAsB2B = null) =>
        CheckWithSirenClassification(xml, processedAsB2B);

    /// <summary>Checks routing with optional authenticated classifications of unmarked seller and buyer identifiers.</summary>
    public static FrenchInvoice15BusinessResult CheckWithSirenClassification(byte[] xml, bool? processedAsB2B = null,
        string? sellerSiren = null, string? buyerSiren = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            string? type;
            bool b2bNote;
            XElement? seller, buyer;
            bool ciiDocument;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                ciiDocument = true;
                var document = root.Element(cii + "ExchangedDocument");
                type = (string?)document?.Element(ram + "TypeCode");
                b2bNote = (document?.Elements(ram + "IncludedNote") ?? []).Any(n => (string?)n.Element(ram + "SubjectCode") == "BAR" && (string?)n.Element(ram + "Content") == "B2B");
                var agreement = root.Element(cii + "SupplyChainTradeTransaction")?.Element(ram + "ApplicableHeaderTradeAgreement");
                seller = agreement?.Element(ram + "SellerTradeParty");
                buyer = agreement?.Element(ram + "BuyerTradeParty");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                ciiDocument = false;
                type = (string?)root.Element(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                b2bNote = root.Elements(cbc + "Note").Any(n => n.Value == "#BAR#B2B");
                seller = root.Element(cac + "AccountingSupplierParty")?.Element(cac + "Party");
                buyer = root.Element(cac + "AccountingCustomerParty")?.Element(cac + "Party");
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            if (!b2bNote && processedAsB2B is null) return Incomplete();
            if (!b2bNote && processedAsB2B == false) return new(true, []);
            if (string.IsNullOrWhiteSpace(type) || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(type)) return Incomplete();
            var selfBilled = SelfBillingTypes.Contains(type);
            var classifiedSiren = selfBilled ? sellerSiren : buyerSiren;
            var party = selfBilled ? seller : buyer;
            var ids = (ciiDocument
                ? party?.Elements(ram + "SpecifiedLegalOrganization").SelectMany(x => x.Elements(ram + "ID")) ?? []
                : party?.Elements(cac + "PartyLegalEntity").SelectMany(x => x.Elements(cbc + "CompanyID")) ?? []).Take(2).ToArray();
            var addresses = (ciiDocument
                ? party?.Elements(ram + "URIUniversalCommunication").SelectMany(x => x.Elements(ram + "URIID")) ?? []
                : party?.Elements(cbc + "EndpointID") ?? []).Take(2).ToArray();
            if (addresses.Length > 1 || addresses.Any(x => x.HasElements)) return Incomplete();
            var rule = selfBilled ? "BR-FR-22" : "BR-FR-21";
            if (addresses.Length == 0 || (string?)addresses[0].Attribute("schemeID") != "0225")
                return new(true, [new Issue("france-invoice-1.5", "error", "The B2B routing address must use scheme 0225.", rule)]);
            if (ids.Length != 1 || ids[0].HasElements || ids[0].Value.Length != 9 || ids[0].Value.Any(c => c is < '0' or > '9')) return Incomplete();
            var scheme = (string?)ids[0].Attribute("schemeID");
            if ((scheme != "0002" && !(scheme is null && classifiedSiren == ids[0].Value)) ||
                (classifiedSiren is not null && classifiedSiren != ids[0].Value)) return Incomplete();
            var invalid = !addresses[0].Value.StartsWith(ids[0].Value, StringComparison.Ordinal);
            return new(true, invalid ? [new Issue("france-invoice-1.5", "error", "The B2B routing address must start with the applicable party's SIREN.", rule)] : []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return Incomplete();
        }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "B2B routing context or unambiguous party identifiers are unavailable.")]);
}
