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
            bool sellerParentAmbiguous, buyerParentAmbiguous;
            static (XElement? Element, bool Ambiguous) Unique(IEnumerable<XElement> candidates)
            {
                var values = candidates.Take(2).ToArray();
                return (values.Length == 1 ? values[0] : null, values.Length > 1);
            }
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var (transaction, multipleTransactions) = Unique(root.Elements(cii + "SupplyChainTradeTransaction"));
                var (agreement, multipleAgreements) = Unique(transaction?.Elements(ram + "ApplicableHeaderTradeAgreement") ?? []);
                var (sellerParty, multipleSellers) = Unique(agreement?.Elements(ram + "SellerTradeParty") ?? []);
                var (buyerParty, multipleBuyers) = Unique(agreement?.Elements(ram + "BuyerTradeParty") ?? []);
                sellerParentAmbiguous = multipleTransactions || multipleAgreements || multipleSellers;
                buyerParentAmbiguous = multipleTransactions || multipleAgreements || multipleBuyers;
                var (sellerCommunication, multipleSellerCommunications) = Unique(sellerParty?.Elements(ram + "URIUniversalCommunication") ?? []);
                var (buyerCommunication, multipleBuyerCommunications) = Unique(buyerParty?.Elements(ram + "URIUniversalCommunication") ?? []);
                sellerParentAmbiguous |= multipleSellerCommunications;
                buyerParentAmbiguous |= multipleBuyerCommunications;
                sellerAddresses = sellerCommunication?.Elements(ram + "URIID") ?? [];
                buyerAddresses = buyerCommunication?.Elements(ram + "URIID") ?? [];
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var (supplier, multipleSuppliers) = Unique(root.Elements(cac + "AccountingSupplierParty"));
                var (customer, multipleCustomers) = Unique(root.Elements(cac + "AccountingCustomerParty"));
                var (sellerParty, multipleSellers) = Unique(supplier?.Elements(cac + "Party") ?? []);
                var (buyerParty, multipleBuyers) = Unique(customer?.Elements(cac + "Party") ?? []);
                sellerParentAmbiguous = multipleSuppliers || multipleSellers;
                buyerParentAmbiguous = multipleCustomers || multipleBuyers;
                sellerAddresses = sellerParty?.Elements(cbc + "EndpointID") ?? [];
                buyerAddresses = buyerParty?.Elements(cbc + "EndpointID") ?? [];
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var seller = sellerAddresses.Take(2).ToArray();
            var buyer = buyerAddresses.Take(2).ToArray();
            if (expectsLifecycleStatuses == false) return new(true, []);
            var sellerAmbiguous = sellerParentAmbiguous || seller.Length > 1 || seller.Any(x => x.HasElements);
            var buyerAmbiguous = buyerParentAmbiguous || buyer.Length > 1 || buyer.Any(x => x.HasElements);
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
            XElement? seller, buyer;
            bool ciiDocument, sellerAmbiguous, buyerAmbiguous;
            static (XElement? Element, bool Ambiguous) Unique(IEnumerable<XElement> candidates)
            {
                var values = candidates.Take(2).ToArray();
                return (values.Length == 1 ? values[0] : null, values.Length > 1);
            }
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                ciiDocument = true;
                var (document, multipleDocuments) = Unique(root.Elements(cii + "ExchangedDocument"));
                var (typeElement, multipleTypes) = Unique(document?.Elements(ram + "TypeCode") ?? []);
                if (multipleDocuments || multipleTypes || typeElement?.HasElements == true) return Incomplete();
                type = (string?)typeElement;
                var (transaction, multipleTransactions) = Unique(root.Elements(cii + "SupplyChainTradeTransaction"));
                var (agreement, multipleAgreements) = Unique(transaction?.Elements(ram + "ApplicableHeaderTradeAgreement") ?? []);
                (seller, sellerAmbiguous) = Unique(agreement?.Elements(ram + "SellerTradeParty") ?? []);
                (buyer, buyerAmbiguous) = Unique(agreement?.Elements(ram + "BuyerTradeParty") ?? []);
                sellerAmbiguous |= multipleTransactions || multipleAgreements;
                buyerAmbiguous |= multipleTransactions || multipleAgreements;
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                ciiDocument = false;
                var (typeElement, multipleTypes) = Unique(root.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")));
                if (multipleTypes || typeElement?.HasElements == true) return Incomplete();
                type = (string?)typeElement;
                var (supplier, multipleSuppliers) = Unique(root.Elements(cac + "AccountingSupplierParty"));
                var (customer, multipleCustomers) = Unique(root.Elements(cac + "AccountingCustomerParty"));
                (seller, sellerAmbiguous) = Unique(supplier?.Elements(cac + "Party") ?? []);
                (buyer, buyerAmbiguous) = Unique(customer?.Elements(cac + "Party") ?? []);
                sellerAmbiguous |= multipleSuppliers;
                buyerAmbiguous |= multipleCustomers;
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var b2b = FrenchInvoice15B2bContext.Resolve(root, processedAsB2B);
            if (b2b is null) return Incomplete();
            if (b2b == false) return new(true, []);
            if (string.IsNullOrWhiteSpace(type) || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(type)) return Incomplete();
            var selfBilled = SelfBillingTypes.Contains(type);
            if (selfBilled ? sellerAmbiguous : buyerAmbiguous) return Incomplete();
            var classifiedSiren = selfBilled ? sellerSiren : buyerSiren;
            var party = selfBilled ? seller : buyer;
            var legal = party?.Elements(ciiDocument ? ram + "SpecifiedLegalOrganization" : cac + "PartyLegalEntity").Take(2).ToArray() ?? [];
            var ids = legal.Elements(ciiDocument ? ram + "ID" : cbc + "CompanyID").Take(2).ToArray();
            var communications = ciiDocument ? party?.Elements(ram + "URIUniversalCommunication").Take(2).ToArray() ?? [] : [];
            var addresses = ciiDocument ? communications.Elements(ram + "URIID").Take(2).ToArray()
                : party?.Elements(cbc + "EndpointID").Take(2).ToArray() ?? [];
            if (communications.Length > 1 || addresses.Length > 1) return Incomplete();
            var rule = selfBilled ? "BR-FR-22" : "BR-FR-21";
            if (addresses.Length == 0 || (string?)addresses[0].Attribute("schemeID") != "0225")
                return new(true, [new Issue("france-invoice-1.5", "error", "The B2B routing address must use scheme 0225.", rule)]);
            if (addresses[0].HasElements || legal.Length > 1 || ids.Length != 1 || ids[0].HasElements || ids[0].Value.Length != 9 || ids[0].Value.Any(c => c is < '0' or > '9')) return Incomplete();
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
