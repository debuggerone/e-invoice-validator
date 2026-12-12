// Checks French seller and buyer SIREN requirements using caller-supplied directory evidence.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated directory status for one SIREN and exact invoice.</summary>
public sealed record FrenchInvoice15DirectoryEvidence(string InputSha256, string Siren, bool IsActive);

/// <summary>Checks BR-FR-10/11; directory evidence must be authenticated by the caller.</summary>
public static class FrenchInvoice15DirectorySupplement
{
    /// <summary>Checks one party using a source-bound, caller-authenticated directory fact.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchInvoice15DirectoryEvidence evidence, bool seller, bool? processedAsB2B)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        var snapshot = (byte[])xml.Clone();
        var valid = evidence.InputSha256 is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit) &&
            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Security.Cryptography.SHA256.HashData(snapshot), Convert.FromHexString(hash)) &&
            evidence.Siren is { Length: 9 } siren && siren.All(c => c is >= '0' and <= '9');
        var result = CheckWithSirenClassification(snapshot, valid && seller ? evidence.IsActive : null, valid && !seller ? evidence.IsActive : null,
            processedAsB2B, checkSeller: seller, checkBuyer: !seller,
            sellerSiren: valid && seller ? evidence.Siren : null, buyerSiren: valid && !seller ? evidence.Siren : null);
        return valid ? result : new(false, result.Issues.Concat([new Issue("france-invoice-1.5", "information", "Directory evidence does not match the captured invoice.", seller ? "BR-FR-10" : "BR-FR-11")]).ToArray());
    }
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? sellerRegistered, bool? buyerRegistered, bool? processedAsB2B,
        bool checkSeller = true, bool checkBuyer = true) =>
        CheckWithSirenClassification(xml, sellerRegistered, buyerRegistered, processedAsB2B, checkSeller, checkBuyer);

    /// <summary>Checks directory evidence with optional explicit classifications bound to the exact XML identifiers.</summary>
    public static FrenchInvoice15BusinessResult CheckWithSirenClassification(byte[] xml, bool? sellerRegistered, bool? buyerRegistered, bool? processedAsB2B,
        bool checkSeller = true, bool checkBuyer = true, string? sellerSiren = null, string? buyerSiren = null)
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
            bool ciiDocument, b2bNote, sellerAmbiguous, buyerAmbiguous;
            static (XElement? Element, bool Ambiguous) Unique(IEnumerable<XElement> candidates)
            {
                var values = candidates.Take(2).ToArray();
                return (values.Length == 1 ? values[0] : null, values.Length > 1);
            }
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                ciiDocument = true;
                var (transaction, multipleTransactions) = Unique(root.Elements(cii + "SupplyChainTradeTransaction"));
                var (agreement, multipleAgreements) = Unique(transaction?.Elements(ram + "ApplicableHeaderTradeAgreement") ?? []);
                (seller, sellerAmbiguous) = Unique(agreement?.Elements(ram + "SellerTradeParty") ?? []);
                (buyer, buyerAmbiguous) = Unique(agreement?.Elements(ram + "BuyerTradeParty") ?? []);
                sellerAmbiguous |= multipleTransactions || multipleAgreements;
                buyerAmbiguous |= multipleTransactions || multipleAgreements;
                b2bNote = (root.Element(cii + "ExchangedDocument")?.Elements(ram + "IncludedNote") ?? [])
                    .Any(n => (string?)n.Element(ram + "SubjectCode") == "BAR" && (string?)n.Element(ram + "Content") == "B2B");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                ciiDocument = false;
                var (supplier, multipleSuppliers) = Unique(root.Elements(cac + "AccountingSupplierParty"));
                var (customer, multipleCustomers) = Unique(root.Elements(cac + "AccountingCustomerParty"));
                (seller, sellerAmbiguous) = Unique(supplier?.Elements(cac + "Party") ?? []);
                (buyer, buyerAmbiguous) = Unique(customer?.Elements(cac + "Party") ?? []);
                sellerAmbiguous |= multipleSuppliers;
                buyerAmbiguous |= multipleCustomers;
                b2bNote = root.Elements(cbc + "Note").Any(n => n.Value == "#BAR#B2B");
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = true;
            void CheckParty(XElement? party, bool? registered, string rule, string? classifiedSiren)
            {
                var ids = (ciiDocument
                    ? party?.Elements(ram + "SpecifiedLegalOrganization").SelectMany(x => x.Elements(ram + "ID")) ?? []
                    : party?.Elements(cac + "PartyLegalEntity").SelectMany(x => x.Elements(cbc + "CompanyID")) ?? []).Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(x => x.HasElements)) { complete = false; return; }
                if (classifiedSiren is not null && (classifiedSiren.Length != 9 || classifiedSiren.Any(c => c is < '0' or > '9') ||
                    ids.Length != 1 || ids[0].Value != classifiedSiren ||
                    (ids[0].Attribute("schemeID") is not null && (string?)ids[0].Attribute("schemeID") != "0002")))
                {
                    complete = false;
                    issues.Add(new Issue("france-invoice-1.5", "information", "The supplied SIREN classification does not match the invoice identifier.", rule));
                    return;
                }
                if (ids.Length == 1 && ids[0].Attribute("schemeID") is null && ids[0].Value.Length == 9 &&
                    ids[0].Value.All(c => c is >= '0' and <= '9'))
                {
                    if (classifiedSiren is null)
                    {
                        complete = false;
                        issues.Add(new Issue("france-invoice-1.5", "information", "The unmarked legal identifier needs authenticated SIREN classification.", rule));
                    }
                    else if (registered is null) complete = false;
                    else if (registered == false) issues.Add(new Issue("france-invoice-1.5", "error", "The supplied directory evidence does not establish an active SIREN.", rule));
                    return;
                }
                if (ids.Length == 0 || (string?)ids[0].Attribute("schemeID") != "0002" || ids[0].Value.Length != 9 || ids[0].Value.Any(c => c is < '0' or > '9'))
                {
                    issues.Add(new Issue("france-invoice-1.5", "error", "A nine-digit legal SIREN is required.", rule));
                    return;
                }
                if (registered is null) { complete = false; return; }
                if (registered == false) issues.Add(new Issue("france-invoice-1.5", "error", "The supplied directory evidence does not establish an active SIREN.", rule));
            }
            if (checkSeller)
            {
                if (sellerAmbiguous) { complete = false; issues.Add(new Issue("france-invoice-1.5", "information", "Seller party is ambiguous.", "BR-FR-10")); }
                else CheckParty(seller, sellerRegistered, "BR-FR-10", sellerSiren);
            }
            if (checkBuyer)
            {
                if (b2bNote || processedAsB2B == true)
                {
                    if (buyerAmbiguous) { complete = false; issues.Add(new Issue("france-invoice-1.5", "information", "Buyer party is ambiguous.", "BR-FR-11")); }
                    else CheckParty(buyer, buyerRegistered, "BR-FR-11", buyerSiren);
                }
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
