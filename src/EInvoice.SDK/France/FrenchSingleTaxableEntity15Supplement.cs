// Checks the 1.5 single-taxable-entity cross-field requirements.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of selected single-taxable-entity checks and external evidence.</summary>
public sealed record FrenchSingleTaxableEntity15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks CO-13 through CO-15 with directory membership supplied by the caller.</summary>
public static class FrenchSingleTaxableEntity15Supplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchSingleTaxableEntity15Result Check(byte[] xml, bool? sellerSirenListedInDirectory)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            bool note;
            IEnumerable<XElement> identifiers;
            XElement? representative;
            string? vat;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                note = (root.Element(Cii + "ExchangedDocument")?.Elements(Ram + "IncludedNote") ?? [])
                    .Any(n => (string?)n.Element(Ram + "SubjectCode") == "TXD" && (string?)n.Element(Ram + "Content") == "MEMBRE_ASSUJETTI_UNIQUE");
                var agreement = root.Element(Cii + "SupplyChainTradeTransaction")?.Element(Ram + "ApplicableHeaderTradeAgreement");
                identifiers = agreement?.Element(Ram + "SellerTradeParty")?.Elements(Ram + "GlobalID") ?? [];
                representative = agreement?.Element(Ram + "SellerTaxRepresentativeTradeParty");
                vat = representative?.Elements(Ram + "SpecifiedTaxRegistration").Select(t => t.Element(Ram + "ID"))
                    .Where(i => (string?)i?.Attribute("schemeID") == "VA").Select(i => i?.Value).FirstOrDefault();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                note = root.Elements(Cbc + "Note").Any(n => n.Value == "#TXD#MEMBRE_ASSUJETTI_UNIQUE");
                identifiers = (root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")?.Elements(Cac + "PartyIdentification") ?? []).SelectMany(p => p.Elements(Cbc + "ID"));
                representative = root.Element(Cac + "TaxRepresentativeParty");
                vat = (string?)representative?.Element(Cac + "PartyTaxScheme")?.Element(Cbc + "CompanyID");
            }
            else return Incomplete();
            var sirens = identifiers.Where(i => (string?)i.Attribute("schemeID") == "0231").Select(i => i.Value).ToArray();
            if (sirens.Length > 1) return Incomplete();
            var hasSiren = sirens.Length == 1 && !string.IsNullOrWhiteSpace(sirens[0]);
            var issues = new List<Issue>();
            void Add(string rule, string message) => issues.Add(new Issue("france-invoice-1.5", "error", message, rule));
            if (hasSiren && (sirens[0].Length != 9 || sirens[0].Any(c => c is < '0' or > '9')))
                Add(note ? "BR-FR-CO-13" : "BR-FR-CO-14", "The single taxable entity identifier must be a nine-digit SIREN.");
            if (note && !hasSiren) Add("BR-FR-CO-13", "The single taxable entity note requires its seller SIREN with scheme 0231.");
            if (hasSiren && !note) Add("BR-FR-CO-14", "The single taxable entity seller SIREN requires the corresponding TXD note.");
            if ((note || hasSiren) && (representative is null || string.IsNullOrWhiteSpace(vat)))
                Add("BR-FR-CO-15", "The single taxable entity requires a tax representative and VAT identifier.");
            else if ((note || hasSiren) && vat is not null &&
                     (vat.Length < 3 || vat[0] is < 'A' or > 'Z' || vat[1] is < 'A' or > 'Z'))
                Add("BR-FR-CO-15", "The tax representative VAT identifier requires a country-code prefix and identifier.");
            if ((note || hasSiren) && hasSiren && sellerSirenListedInDirectory == false)
                Add(note ? "BR-FR-CO-13" : "BR-FR-CO-14", "The supplied single taxable entity SIREN is not in the platform directory.");
            if ((note || hasSiren) && hasSiren && sellerSirenListedInDirectory is null)
            {
                issues.Add(new Issue("france-invoice-1.5", "information", "Directory membership was not supplied; the single taxable entity directory check remains unchecked."));
                return new(false, issues.AsReadOnly());
            }
            return new(true, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchSingleTaxableEntity15Result Incomplete() => new(false, [new Issue("france-invoice-1.5", "error", "The single taxable entity checks could not be completed.")]);
}
