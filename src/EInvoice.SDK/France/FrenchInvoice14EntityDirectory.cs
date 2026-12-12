using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated directory lookup bound to the exact invoice and single-taxable-entity SIREN.</summary>
public sealed record FrenchInvoice14EntityDirectoryEvidence(string InputSha256, string EntitySiren, bool IsListed);

/// <summary>Checks the published 1.4 single-taxable-entity directory requirement (BR-FR-CO-13).</summary>
public static class FrenchInvoice14EntityDirectory
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice14EntityDirectoryEvidence? evidence)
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
            XElement[] sellers;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var agreements = tx.Elements(ram + "ApplicableHeaderTradeAgreement").Take(2).ToArray();
                if (tx.Length != 1 || agreements.Length != 1) return Incomplete();
                sellers = agreements.Elements(ram + "SellerTradeParty").Take(2).ToArray();
            }
            else
            {
                var suppliers = root.Elements(cac + "AccountingSupplierParty").Take(2).ToArray();
                if (suppliers.Length != 1) return Incomplete();
                sellers = suppliers.Elements(cac + "Party").Take(2).ToArray();
            }
            if (sellers.Length != 1) return Incomplete();
            var identifiers = isCii ? sellers[0].Elements(ram + "GlobalID").Take(10001).ToArray() : sellers[0].Elements(cac + "PartyIdentification").Elements(cbc + "ID").Take(10001).ToArray();
            if (identifiers.Length > 10000) return Incomplete();
            var entity = identifiers.Where(id => (string?)id.Attribute("schemeID") == "0231").Take(2).ToArray();
            if (entity.Length == 0) return evidence is null ? new(true, []) : Incomplete();
            if (entity.Length != 1 || entity[0].HasElements) return Incomplete();
            // BR-FR-32 normalizes surrounding XML whitespace before checking
            // this identifier; bind the directory lookup to the same value.
            var siren = entity[0].Value.Trim(' ', '\t', '\r', '\n');
            if (siren.Length != 9 || siren.Any(c => c is < '0' or > '9')) return Incomplete();
            if (evidence is null || evidence.EntitySiren != siren || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            return evidence.IsListed ? new(true, []) : new(true, [new Issue("france-invoice-1.4", "error", "The single-taxable-entity SIREN is not listed in the authenticated directory lookup.", "BR-FR-CO-13")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Single-taxable-entity directory evidence is missing or ambiguous.", "BR-FR-CO-13")]);
}
