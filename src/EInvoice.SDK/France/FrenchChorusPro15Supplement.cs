// Checks the added French 1.5 Chorus Pro rules with explicit directory evidence.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of selected Chorus Pro checks, including explicit directory-evidence status.</summary>
public sealed record FrenchChorusPro15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>
/// Checks CPRO-19 and CPRO-51 through CPRO-57 for documents addressed to Chorus Pro.
/// Directory membership is supplied by the caller and is not fetched or authenticated here.
/// The result supplements, and does not replace, schema and profile validation.
/// </summary>
public static class FrenchChorusPro15Supplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> UnsupportedTypes = new(StringComparer.Ordinal) { "389", "501", "500", "471", "473", "261", "502" };

    public static FrenchChorusPro15Result Check(byte[] xml, bool? endpointListedInDirectory, string? buyerSiren = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            string? type, documentId, endpoint;
            IEnumerable<XElement> identifiers, legalIdentifiers;
            bool sublines;
            int lineCount;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                var document = root.Element(Cii + "ExchangedDocument");
                type = (string?)document?.Element(Ram + "TypeCode");
                documentId = (string?)document?.Element(Ram + "ID");
                var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
                lineCount = transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem").Count() ?? 0;
                var buyer = transaction?.Element(Ram + "ApplicableHeaderTradeAgreement")?.Element(Ram + "BuyerTradeParty");
                endpoint = (string?)buyer?.Element(Ram + "URIUniversalCommunication")?.Element(Ram + "URIID");
                legalIdentifiers = (buyer?.Elements(Ram + "SpecifiedLegalOrganization") ?? []).SelectMany(p => p.Elements(Ram + "ID"));
                identifiers = buyer?.Elements(Ram + "GlobalID") ?? [];
                sublines = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "AssociatedDocumentLineDocument"))
                    .Any(l => l.Element(Ram + "ParentLineID") is not null || l.Element(Ram + "LineStatusReasonCode") is not null);
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                type = (string?)root.Element(Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                documentId = (string?)root.Element(Cbc + "ID");
                lineCount = root.Elements().Count(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine");
                var buyer = root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party");
                endpoint = (string?)buyer?.Element(Cbc + "EndpointID");
                legalIdentifiers = (buyer?.Elements(Cac + "PartyLegalEntity") ?? []).SelectMany(p => p.Elements(Cbc + "CompanyID"));
                identifiers = (buyer?.Elements(Cac + "PartyIdentification") ?? []).SelectMany(p => p.Elements(Cbc + "ID"));
                sublines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "BillingReference"))
                    .Any(r => !string.IsNullOrWhiteSpace(documentId) && (string?)r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == documentId &&
                        (r.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is not null || r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode") is not null));
            }
            else return Incomplete();
            if (string.IsNullOrWhiteSpace(type)) return Incomplete();
            var allIdentifiers = identifiers.ToArray();
            var routing = allIdentifiers.Where(i => (string?)i.Attribute("schemeID") == "0224").Select(i => i.Value).ToArray();
            var siret = allIdentifiers.Where(i => (string?)i.Attribute("schemeID") == "0009").Select(i => i.Value).ToArray();
            var legalIds = legalIdentifiers.ToArray();
            var suppliedSirenValid = buyerSiren is null || (buyerSiren.Length == 9 && buyerSiren.All(c => c is >= '0' and <= '9'));
            var sirens = legalIds.Where(i => !i.HasElements && !string.IsNullOrWhiteSpace(i.Value) &&
                ((string?)i.Attribute("schemeID") == "0002" || (buyerSiren is not null && suppliedSirenValid && i.Attribute("schemeID") is null && i.Value == buyerSiren)))
                .Select(i => i.Value).ToArray();
            var sirenBound = sirens.Length == 1 && suppliedSirenValid && (buyerSiren is null || sirens[0] == buyerSiren);
            var complete = routing.Length <= 1 && siret.Length <= 1 && sirenBound;
            var issues = new List<Issue>();
            void Add(string rule, string message) => issues.Add(new Issue("france-chorus-pro-1.5", "error", message, rule));
            if (lineCount >= 1_000_000) Add("BR-FR-CPRO-19", "A Chorus Pro invoice must contain fewer than one million invoice lines.");
            if (UnsupportedTypes.Contains(type)) Add("BR-FR-CPRO-51", "This self-billing invoice type is not accepted by Chorus Pro under the selected rule edition.");
            if (sublines) Add("BR-FR-CPRO-52", "Invoice sub-lines or line grouping are not accepted by Chorus Pro under the selected rule edition.");
            if (string.IsNullOrWhiteSpace(endpoint) || endpointListedInDirectory == false) Add("BR-FR-CPRO-54", "A public buyer endpoint present in the platform directory is required.");
            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                if (sirenBound && (endpoint.Length < 9 || endpoint[..9] != sirens[0])) Add("BR-FR-CPRO-55", "The endpoint must begin with the buyer SIREN.");
                if (siret.Length <= 1 && (endpoint.Length < 24 || siret.Length != 1 || endpoint.Substring(10, 14) != siret[0])) Add("BR-FR-CPRO-56", "The endpoint must include the buyer SIRET in the specified position.");
                var endpointRouting = endpoint.Length > 24 ? endpoint.Length > 25 ? endpoint[25..] : "" : null;
                if (routing.Length == 1 && (string.IsNullOrWhiteSpace(routing[0]) || endpointRouting is null || endpointRouting != routing[0])) Add("BR-FR-CPRO-53", "The endpoint routing suffix must match the buyer routing code.");
                if (routing.Length <= 1 && endpoint.Length > 24 && (routing.Length != 1 || string.IsNullOrWhiteSpace(routing[0]) || endpointRouting != routing[0])) Add("BR-FR-CPRO-57", "The endpoint suffix must match the buyer routing code.");
            }
            if (!complete)
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The buyer SIREN is missing or ambiguous, or the routing code or SIRET is ambiguous."));
            if (endpointListedInDirectory is null && !string.IsNullOrWhiteSpace(endpoint))
            {
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "Directory membership was not supplied; CPRO-54 remains unchecked.", "BR-FR-CPRO-54"));
                complete = false;
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchChorusPro15Result Incomplete() => new(false, [new Issue("france-chorus-pro-1.5", "error", "The Chorus Pro checks could not be completed.")]);
}
