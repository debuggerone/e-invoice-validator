// Checks the French 1.5 VAT exemption restriction for mapped invoice fields.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of the named supplemental business check, not complete invoice validation.</summary>
public sealed record FrenchInvoice15BusinessResult(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks selected French VAT exemption rules on mapped UBL and CII fields.</summary>
public static class FrenchInvoice15BusinessSupplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> CreditTypes = new(StringComparer.Ordinal) { "261", "262", "381", "396", "502", "503" };
    private static readonly HashSet<string> ProcessingTypes = new(StringComparer.Ordinal) { "B2B", "B2BINT", "B2C", "OUTOFSCOPE", "ARCHIVEONLY" };
    private static readonly HashSet<string> ExclusiveProcessingTypes = new(StringComparer.Ordinal) { "B2B", "B2BINT", "B2C", "B2CINT", "OUTOFSCOPE", "ARCHIVEONLY" };
    private static readonly HashSet<string> SelfBillingTypes = new(StringComparer.Ordinal) { "389", "261", "501", "500", "502", "471", "473" };

    /// <summary>Preserves the original business-check signature for existing compiled callers.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? sellerInFranchise, IReadOnlyDictionary<string, string>? deliverySirens, bool requireFranchiseContext) =>
        Check(xml, sellerInFranchise, deliverySirens, requireFranchiseContext, sellerLegalSiren: null, buyerLegalSiren: null);

    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? sellerInFranchise = null, IReadOnlyDictionary<string, string>? deliverySirens = null, bool requireFranchiseContext = false,
        string? sellerLegalSiren = null, string? buyerLegalSiren = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            string? type;
            string? process;
            string? sellerSiren, sellerVat, sellerFiscalId;
            IEnumerable<XElement> taxes;
            var ciiDocument = root.Name == Cii + "CrossIndustryInvoice";
            var ambiguousBreakdown = false;
            var ambiguousSellerFiscalFields = false;
            IEnumerable<XElement> routingIdentifiers;
            IEnumerable<string> processingNotes;
            var ambiguousProcessingNotes = false;
            IEnumerable<XElement> itemProperties;
            IEnumerable<XElement> parties;
            IEnumerable<string?> headerObjectSchemes;
            IEnumerable<IEnumerable<string?>> lineObjectSchemes;
            IEnumerable<string?> attachmentDescriptions;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                if (root.Elements(Cii + "SupplyChainTradeTransaction").Take(2).Count() > 1) return Incomplete();
                try { type = SingleValue(SingleElement(root, Cii + "ExchangedDocument"), Ram + "TypeCode"); }
                catch (InvalidDataException) { type = null; }
                process = (string?)root.Element(Cii + "ExchangedDocumentContext")?.Element(Ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram + "ID");
                var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
                headerObjectSchemes = (transaction?.Element(Ram + "ApplicableHeaderTradeAgreement")?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                    .Where(d => (string?)d.Element(Ram + "TypeCode") == "130" && d.Element(Ram + "IssuerAssignedID") is not null)
                    .Select(d => (string?)d.Element(Ram + "ReferenceTypeCode"));
                attachmentDescriptions = (transaction?.Element(Ram + "ApplicableHeaderTradeAgreement")?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                    .Where(d => (string?)d.Element(Ram + "TypeCode") == "916")
                    .Select(d => d.Elements(Ram + "Name").Any(x => x.Value == "LISIBLE") ? "LISIBLE" : null);
                lineObjectSchemes = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .Select(l => (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                        .Where(d => (string?)d.Element(Ram + "TypeCode") == "130" && d.Element(Ram + "IssuerAssignedID") is not null)
                        .Select(d => (string?)d.Element(Ram + "ReferenceTypeCode")));
                parties = (transaction?.Descendants() ?? []).Where(p => p.Name.Namespace == Ram && p.Name.LocalName.EndsWith("TradeParty", StringComparison.Ordinal));
                itemProperties = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct")).SelectMany(p => p.Elements(Ram + "ApplicableProductCharacteristic"));
                routingIdentifiers = (transaction?.Descendants(Ram + "GlobalID") ?? [])
                    .Where(i => i.Parent?.Name.LocalName.EndsWith("TradeParty", StringComparison.Ordinal) == true && (string?)i.Attribute("schemeID") == "0224");
                var documents = root.Elements(Cii + "ExchangedDocument").Take(2).ToArray();
                processingNotes = (documents.Length == 1 ? documents[0].Elements(Ram + "IncludedNote") : Enumerable.Empty<XElement>())
                    .Where(n => (string?)n.Element(Ram + "SubjectCode") == "BAR")
                    .Select(n => (string?)n.Element(Ram + "Content") ?? "");
                var seller = transaction?.Element(Ram + "ApplicableHeaderTradeAgreement")?.Element(Ram + "SellerTradeParty");
                var sellerIdentifiers = seller?.Elements(Ram + "SpecifiedLegalOrganization").Elements(Ram + "ID").Take(2).ToArray() ?? [];
                ambiguousSellerFiscalFields = transaction?.Elements(Ram + "ApplicableHeaderTradeAgreement").Skip(1).Any() == true ||
                    transaction?.Element(Ram + "ApplicableHeaderTradeAgreement")?.Elements(Ram + "SellerTradeParty").Skip(1).Any() == true ||
                    sellerIdentifiers.Length > 1 || sellerIdentifiers.Any(id => id.HasElements);
                sellerSiren = sellerIdentifiers.Length == 1 && !sellerIdentifiers[0].HasElements ? sellerIdentifiers[0].Value : null;
                var registrations = seller?.Elements(Ram + "SpecifiedTaxRegistration").Select(t => t.Element(Ram + "ID")).Where(i => i is not null).ToArray() ?? [];
                ambiguousSellerFiscalFields |= registrations.Where(i => (string?)i!.Attribute("schemeID") is "VA" or "FC")
                    .Any(i => i!.HasElements) || registrations.Where(i => (string?)i!.Attribute("schemeID") == "VA").Skip(1).Any() ||
                    registrations.Where(i => (string?)i!.Attribute("schemeID") == "FC").Skip(1).Any();
                sellerVat = registrations.Where(i => (string?)i!.Attribute("schemeID") == "VA").Select(i => i!.Value).FirstOrDefault();
                sellerFiscalId = registrations.Where(i => (string?)i!.Attribute("schemeID") == "FC").Select(i => i!.Value).FirstOrDefault();
                var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
                var header = (settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Concat((settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).SelectMany(a => a.Elements(Ram + "CategoryTradeTax")));
                var lines = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement"))
                    .SelectMany(s => s.Elements(Ram + "ApplicableTradeTax"));
                ambiguousBreakdown = transaction?.Elements(Ram + "ApplicableHeaderTradeSettlement").Skip(1).Any() == true;
                taxes = ambiguousBreakdown ? lines : header.Concat(lines);
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                try { type = SingleValue(root, Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")); }
                catch (InvalidDataException) { type = null; }
                headerObjectSchemes = root.Elements(Cac + "AdditionalDocumentReference").Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130")
                    .Select(d => (string?)d.Element(Cbc + "ID")?.Attribute("schemeID"));
                attachmentDescriptions = root.Elements(Cac + "AdditionalDocumentReference")
                    .Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") != "130")
                    .Select(d => d.Elements(Cbc + "DocumentDescription").Any(x => x.Value == "LISIBLE") ? "LISIBLE" : null);
                lineObjectSchemes = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .Select(l => l.Elements(Cac + "DocumentReference").Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130")
                        .Select(d => (string?)d.Element(Cbc + "ID")?.Attribute("schemeID")));
                parties = root.Descendants().Where(p => p.Name == Cac + "Party" || p.Name == Cac + "TaxRepresentativeParty" ||
                    p.Name == Cac + "ManufacturerParty" || p.Name == Cac + "DeliveryParty" || p.Name == Cac + "AgentParty" ||
                    p.Name == Cac + "PayeeParty" || p.Name == Cac + "PayerParty");
                itemProperties = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "AdditionalItemProperty"));
                process = (string?)root.Element(Cbc + "ProfileID");
                routingIdentifiers = root.Descendants(Cac + "PartyIdentification").SelectMany(p => p.Elements(Cbc + "ID"))
                    .Where(i => (string?)i.Attribute("schemeID") == "0224");
                var notes = root.Elements(Cbc + "Note").ToArray();
                // A grouped UBL note needs authenticated section boundaries;
                // marker-like free text alone cannot classify each section.
                static bool HasLaterMarker(string value)
                {
                    for (var index = 5; index + 4 < value.Length; index++)
                        if (value[index] == '#' && value[index + 4] == '#' &&
                            value.AsSpan(index + 1, 3).ToArray().All(c => c is >= 'A' and <= 'Z')) return true;
                    return false;
                }
                ambiguousProcessingNotes = notes.Any(n => n.Value.Contains("#BAR#", StringComparison.Ordinal) &&
                    (n.HasElements || !n.Value.StartsWith("#BAR#", StringComparison.Ordinal) || HasLaterMarker(n.Value)));
                processingNotes = notes.Where(n => !n.HasElements && n.Value.StartsWith("#BAR#", StringComparison.Ordinal) && !HasLaterMarker(n.Value))
                    .Select(n => n.Value[5..]);
                var seller = root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party");
                var sellerIdentifiers = seller?.Elements(Cac + "PartyLegalEntity").Elements(Cbc + "CompanyID").Take(2).ToArray() ?? [];
                ambiguousSellerFiscalFields = root.Elements(Cac + "AccountingSupplierParty").Skip(1).Any() ||
                    root.Element(Cac + "AccountingSupplierParty")?.Elements(Cac + "Party").Skip(1).Any() == true ||
                    sellerIdentifiers.Length > 1 || sellerIdentifiers.Any(id => id.HasElements);
                sellerSiren = sellerIdentifiers.Length == 1 && !sellerIdentifiers[0].HasElements ? sellerIdentifiers[0].Value : null;
                var registrations = seller?.Elements(Cac + "PartyTaxScheme").ToArray() ?? [];
                ambiguousSellerFiscalFields |= registrations.Any(t => t.Elements(Cac + "TaxScheme").Take(2).Count() > 1 ||
                    t.Elements(Cac + "TaxScheme").Elements(Cbc + "ID").Any(id => id.HasElements));
                var fiscalRegistrations = registrations.Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is "VAT" or "FC").ToArray();
                ambiguousSellerFiscalFields |= fiscalRegistrations.Any(t => t.Elements(Cbc + "CompanyID").Take(2).Count() > 1 || t.Elements(Cbc + "CompanyID").Any(id => id.HasElements)) ||
                    fiscalRegistrations.GroupBy(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")).Any(group => group.Skip(1).Any());
                sellerVat = registrations.Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "VAT")
                    .Select(t => (string?)t.Element(Cbc + "CompanyID")).FirstOrDefault();
                sellerFiscalId = registrations.Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "FC")
                    .Select(t => (string?)t.Element(Cbc + "CompanyID")).FirstOrDefault();
                var header = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).SelectMany(t => t.Elements(Cac + "TaxCategory"))
                    .Concat(root.Elements(Cac + "AllowanceCharge").SelectMany(a => a.Elements(Cac + "TaxCategory")));
                var lines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "ClassifiedTaxCategory"));
                taxes = header.Concat(lines);
            }
            else return Incomplete();
            if (string.IsNullOrWhiteSpace(type)) type = null;
            var creditOnly = false;
            var franchise = false;
            var franchiseBreakdown = false;
            var ambiguousCode = false;
            var codeName = ciiDocument ? Ram + "ExemptionReasonCode" : Cbc + "TaxExemptionReasonCode";
            var categoryName = ciiDocument ? Ram + "CategoryCode" : Cbc + "ID";
            foreach (var tax in taxes)
            {
                if (!tax.Elements(codeName).Any()) continue;
                var breakdown = tax.Parent?.Name == (ciiDocument ? Ram + "ApplicableHeaderTradeSettlement" : Cac + "TaxSubtotal");
                if (!FrenchInvoice15VatExemptionMapping.TryMappedVat(tax, ciiDocument, out var isVat))
                {
                    ambiguousCode = true;
                    ambiguousBreakdown |= breakdown;
                    continue;
                }
                if (!isVat) continue;
                if (!FrenchInvoice15VatExemptionMapping.TryCode(tax, codeName, out var code) ||
                    (breakdown && !ciiDocument && tax.Parent!.Elements(Cac + "TaxCategory").Skip(1).Any()))
                {
                    ambiguousCode = true;
                    ambiguousBreakdown |= breakdown;
                    continue;
                }
                if (code?.Value == FrenchInvoice15VatExemptionMapping.CreditOnlyCode) creditOnly = true;
                if (code?.Value != FrenchInvoice15VatExemptionMapping.FranchiseCode) continue;
                franchise = true;
                if (!breakdown) continue;
                if (!FrenchInvoice15VatExemptionMapping.TryCode(tax, categoryName, out var category)) ambiguousBreakdown = true;
                // UBL category checks normalize XML whitespace; CII uses the
                // category text as supplied in the corresponding source rules.
                else if ((ciiDocument ? category?.Value : category?.Value.Trim(' ', '\t', '\r', '\n')) == "E") franchiseBreakdown = true;
            }
            var missingDeliverySiren = false;
            var missingPartySirenClassification = false;
            var ambiguousPartyIdentifier = false;
            var seenDeliverySirets = new HashSet<string>(StringComparer.Ordinal);
            if (deliverySirens is { Count: > 10000 } || (deliverySirens is not null && deliverySirens.Any(pair =>
                pair.Key is null || pair.Key.Length != 14 || pair.Key.Any(c => c is < '0' or > '9') || pair.Value is null || pair.Value.Length != 9 || pair.Value.Any(c => c is < '0' or > '9'))))
            {
                // Ignore unusable external evidence while retaining independent
                // invoice findings and an incomplete delivery-context result.
                deliverySirens = null;
                missingDeliverySiren = true;
            }
            bool DeliveryMatches(string siret, string[] legalIds)
            {
                seenDeliverySirets.Add(siret);
                if (siret.Length != 14 || siret.Any(c => c is < '0' or > '9')) return false;
                if (legalIds.Length > 0)
                {
                    if (deliverySirens is not null && deliverySirens.TryGetValue(siret, out var suppliedLegal) && !legalIds.Contains(suppliedLegal, StringComparer.Ordinal))
                    {
                        // Conflicting external evidence cannot establish this match,
                        // but unrelated invoice rules can still be assessed.
                        missingDeliverySiren = true;
                        return true;
                    }
                    return legalIds.Any(siren => siren.Length == 9 && siren == siret[..9]);
                }
                if (deliverySirens is not null && deliverySirens.TryGetValue(siret, out var supplied)) return supplied == siret[..9];
                missingDeliverySiren = true;
                return true;
            }
            if (attachmentDescriptions.Count(description => description == "LISIBLE") > 1)
                issues.Add(new Issue("france-invoice-1.5", "error", "Only one supporting document may be designated LISIBLE.", "BR-FR-18"));
            static bool HasDuplicateObjectScheme(IEnumerable<string?> schemes) => schemes
                .Where(s => s is "AFL" or "AVV").Select(s => s!).GroupBy(s => s, StringComparer.Ordinal).Any(g => g.Count() > 1);
            if (HasDuplicateObjectScheme(headerObjectSchemes))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoiced-object scheme AFL or AVV appears more than once at invoice level.", "BR-FR-29"));
            if (lineObjectSchemes.Any(HasDuplicateObjectScheme))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoiced-object scheme AFL or AVV appears more than once on an invoice line.", "BR-FR-30"));
            if (processingNotes.Where(ExclusiveProcessingTypes.Contains).Distinct(StringComparer.Ordinal).Skip(1).Any())
                issues.Add(new Issue("france-invoice-1.5", "error", "BAR notes contain conflicting processing values.", "BR-FR-31"));
            foreach (var party in parties)
            {
                var addresses = ciiDocument
                    ? party.Elements(Ram + "URIUniversalCommunication").SelectMany(c => c.Elements(Ram + "URIID"))
                    : party.Elements(Cbc + "EndpointID");
                foreach (var address in addresses)
                {
                    // XML mixed content does not establish a scalar endpoint;
                    // continue with the other party and identifier checks.
                    if (address.HasElements) { ambiguousPartyIdentifier = true; continue; }
                    if ((string?)address.Attribute("schemeID") == "0225" &&
                        (address.Value.Length == 0 || address.Value.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.'))) &&
                        !issues.Any(i => i.Rule == "BR-FR-23"))
                        issues.Add(new Issue("france-invoice-1.5", "error", "An electronic address using scheme 0225 contains an unsupported character.", "BR-FR-23"));
                    if (FrenchBoundedXml.ExceedsCharacterLimit(address.Value, 125) && !issues.Any(i => i.Rule == "BR-FR-25"))
                        issues.Add(new Issue("france-invoice-1.5", "error", "An electronic address must not exceed 125 characters.", "BR-FR-25"));
                }
                var ids = (ciiDocument ? party.Elements(Ram + "GlobalID") : party.Elements(Cac + "PartyIdentification").SelectMany(p => p.Elements(Cbc + "ID"))).ToArray();
                var schemes = ids.Select(id => (string?)id.Attribute("schemeID")).ToArray();
                if (ids.Length > 1 && (schemes.Any(string.IsNullOrWhiteSpace) || schemes.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct(StringComparer.Ordinal).Count() != ids.Length) &&
                    !issues.Any(i => i.Rule == "BR-FR-CO-10"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "Multiple private identifiers require distinct scheme identifiers.", "BR-FR-CO-10"));
                var isSeller = ciiDocument
                    ? party.Name == Ram + "SellerTradeParty" && party.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && party.Parent?.Parent?.Name == Cii + "SupplyChainTradeTransaction"
                    : party.Name == Cac + "Party" && party.Parent?.Name == Cac + "AccountingSupplierParty" && party.Parent.Parent == root;
                if (!isSeller && schemes.Any(s => s == "0231") && !issues.Any(i => i.Rule == "BR-FR-CO-11"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "The single-taxable-entity identifier is restricted to the seller.", "BR-FR-CO-11"));
                var siretIds = ids.Where(id => (string?)id.Attribute("schemeID") == "0009" && !id.HasElements).Select(id => id.Value).ToArray();
                var legalGroups = (ciiDocument ? party.Elements(Ram + "SpecifiedLegalOrganization") : party.Elements(Cac + "PartyLegalEntity")).Take(2).ToArray();
                var legalIdentifiers = legalGroups.SelectMany(p => p.Elements(ciiDocument ? Ram + "ID" : Cbc + "CompanyID")).Take(10001).ToArray();
                // A prefix match against one of several legal identifiers does
                // not establish which organization the party actually denotes.
                var ambiguousLegalSiren = legalGroups.Length > 1 || legalIdentifiers.Length > 1 ||
                    legalIdentifiers.Any(id => id.HasElements && (string?)id.Attribute("schemeID") is (null or "0002"));
                if (ambiguousLegalSiren || legalIdentifiers.Length > 10000) ambiguousPartyIdentifier = true;
                if (ids.Concat(legalIdentifiers).Any(id => id.HasElements && (string?)id.Attribute("schemeID") is (null or "0002" or "0009" or "0231")))
                    ambiguousPartyIdentifier = true;
                var legalIds = legalIdentifiers.Where(id => (string?)id.Attribute("schemeID") == "0002" && !id.HasElements).Select(id => id.Value).ToArray();
                var unmarkedLegalIds = legalIdentifiers.Where(id => id.Attribute("schemeID") is null && !id.HasElements &&
                    id.Value.Length == 9 && id.Value.All(c => c is >= '0' and <= '9')).Select(id => id.Value).ToArray();
                var isBuyer = ciiDocument
                    ? party.Name == Ram + "BuyerTradeParty" && party.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && party.Parent?.Parent?.Name == Cii + "SupplyChainTradeTransaction"
                    : party.Name == Cac + "Party" && party.Parent?.Name == Cac + "AccountingCustomerParty" && party.Parent.Parent == root;
                var classifiedSiren = isSeller ? sellerLegalSiren : isBuyer ? buyerLegalSiren : null;
                if (legalIds.Length == 0 && classifiedSiren is not null && unmarkedLegalIds.Length == 1 && classifiedSiren == unmarkedLegalIds[0])
                    legalIds = [classifiedSiren];
                if (ids.Concat(legalIdentifiers).Any(id => !id.HasElements && ((string?)id.Attribute("schemeID") is "0002" or "0231") &&
                        (id.Value.Length != 9 || id.Value.Any(c => c is < '0' or > '9'))) &&
                    !issues.Any(i => i.Rule == "BR-FR-32"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A party identifier using scheme 0002 or 0231 must contain exactly nine digits.", "BR-FR-32"));
                var deliveryParty = ciiDocument && party.Name == Ram + "ShipToTradeParty";
                var invalidSiret = deliveryParty
                    ? siretIds.Select(siret =>
                    {
                        if (ambiguousLegalSiren && siret.Length == 14 && siret.All(c => c is >= '0' and <= '9'))
                        { seenDeliverySirets.Add(siret); missingPartySirenClassification = true; return false; }
                        return !DeliveryMatches(siret, legalIds);
                    }).Any(invalid => invalid)
                    : siretIds.Select(siret =>
                    {
                        if (siret.Length != 14 || siret.Any(c => c is < '0' or > '9')) return true;
                        if (ambiguousLegalSiren) { missingPartySirenClassification = true; return false; }
                        if (legalIds.Any(siren => siren.Length == 9 && siren == siret[..9])) return false;
                        if (legalIds.Length != 0) return true;
                        if (unmarkedLegalIds.Length == 0) return true;
                        missingPartySirenClassification = true;
                        return false;
                    }).ToArray().Any(invalid => invalid);
                if (invalidSiret &&
                    !issues.Any(i => i.Rule == "BR-FR-09"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A SIRET must contain 14 digits and match the party's legal SIREN.", "BR-FR-09"));
            }
            if (!ciiDocument)
            {
                var levels = new[] { root }.Concat(root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"));
                var deliveryIds = levels.SelectMany(l => l.Elements(Cac + "Delivery")).Elements(Cac + "DeliveryLocation").Elements(Cbc + "ID")
                    .Where(id => (string?)id.Attribute("schemeID") == "0009").ToArray();
                if (deliveryIds.Any(id => id.HasElements)) ambiguousPartyIdentifier = true;
                var deliverySirets = deliveryIds.Where(id => !id.HasElements).Select(id => id.Value).ToArray();
                var deliveryMatches = deliverySirets.Select(siret => DeliveryMatches(siret, [])).ToArray();
                if (deliveryMatches.Any(matches => !matches) && !issues.Any(i => i.Rule == "BR-FR-09"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A delivery SIRET must contain 14 digits and match its supplied legal SIREN.", "BR-FR-09"));
            }
            if (deliverySirens is not null && deliverySirens.Keys.Any(key => !seenDeliverySirets.Contains(key)))
                missingDeliverySiren = true;
            var properties = itemProperties.ToArray();
            if (properties.Any(p => string.IsNullOrWhiteSpace((string?)p.Element(ciiDocument ? Ram + "Description" : Cbc + "Name")) &&
                string.IsNullOrWhiteSpace((string?)p.Element(ciiDocument ? Ram + "TypeCode" : Cbc + "NameCode"))))
                issues.Add(new Issue("france-invoice-1.5", "error", "An item property requires a name or attribute code.", "BR-FR-27"));
            if (properties.Any(p =>
            {
                var text = p.Element(ciiDocument ? Ram + "Value" : Cbc + "Value");
                var quantity = p.Element(ciiDocument ? Ram + "ValueMeasure" : Cbc + "ValueQuantity");
                var hasText = !string.IsNullOrWhiteSpace((string?)text);
                var hasQuantity = !string.IsNullOrWhiteSpace((string?)quantity);
                return hasText == hasQuantity || (hasQuantity && string.IsNullOrWhiteSpace((string?)quantity?.Attribute("unitCode")));
            }))
                issues.Add(new Issue("france-invoice-1.5", "error", "An item property requires either a text value or a measured value with a unit, exclusively.", "BR-FR-28"));
            var allowedCharacteristicLists = new HashSet<string>(StringComparer.Ordinal) { "7143", "6063", "7405", "6313", "FACTUR-X" };
            if (properties.SelectMany(p => p.Elements(ciiDocument ? Ram + "TypeCode" : Cbc + "NameCode"))
                .Select(c => (string?)c.Attribute("listID")).Any(id => id is not null && !allowedCharacteristicLists.Contains(id)))
                issues.Add(new Issue("france-invoice-1.5", "error", "The declared item attribute code list is not permitted.", "AFNOR-1.5-CODE-characteristicList"));
            if (type is not null && process is ("S9" or "B9" or "M9") && !SelfBillingTypes.Contains(type))
                issues.Add(new Issue("france-invoice-1.5", "error", "This bidirectional process requires a supported self-billing invoice type.", "BR-FR-BD-13"));
            // Mixed XML content is not a scalar identifier. Keep its result
            // incomplete while still checking every independent scalar ID.
            if (routingIdentifiers.Any(i => i.HasElements)) ambiguousPartyIdentifier = true;
            if (routingIdentifiers.Any(i => !i.HasElements && (i.Value.Length == 0 || i.Value.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.')))))
                issues.Add(new Issue("france-invoice-1.5", "error", "Routing identifiers may contain only ASCII letters, digits, hyphens, underscores and periods.", "BR-FR-24"));
            if (routingIdentifiers.Any(i => !i.HasElements && FrenchBoundedXml.ExceedsCharacterLimit(i.Value, 100)))
                issues.Add(new Issue("france-invoice-1.5", "error", "Routing identifiers must not exceed 100 characters.", "BR-FR-26"));
            if (processingNotes.Any(note => !ProcessingTypes.Contains(note)))
                issues.Add(new Issue("france-invoice-1.5", "error", "The BAR processing note contains an unrecognised value.", "BR-FR-20"));
            if (type is not null && !CreditTypes.Contains(type) && creditOnly)
                issues.Add(new Issue("france-invoice-1.5", "error", "This VAT exemption code is restricted to credit notes.", "BR-FR-CO-18"));
            var unknownFranchise = requireFranchiseContext && sellerInFranchise is null && !franchise;
            var conflictingFranchise = sellerInFranchise == false && franchise;
            if (!conflictingFranchise && (sellerInFranchise == true || franchise))
            {
                if (!franchiseBreakdown && !ambiguousBreakdown)
                    issues.Add(new Issue("france-invoice-1.5", "error", "Franchise requires the specified exemption code and VAT category E.", "BR-FR-CO-16"));
                if (!ambiguousSellerFiscalFields && string.IsNullOrWhiteSpace(sellerVat) && (string.IsNullOrWhiteSpace(sellerSiren) || sellerFiscalId != sellerSiren))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A seller without a VAT number must provide its SIREN as its fiscal identifier.", "BR-FR-CO-16"));
            }
            if (ambiguousSellerFiscalFields && (sellerInFranchise == true || franchise))
                issues.Add(new Issue("france-invoice-1.5", "information", "Seller fiscal identifiers are ambiguous; the franchise identifier check is incomplete.", "BR-FR-CO-16"));
            if (ambiguousProcessingNotes)
                issues.Add(new Issue("france-invoice-1.5", "information", "Grouped or mixed-content processing notes cannot be classified unambiguously."));
            if (missingDeliverySiren)
                issues.Add(new Issue("france-invoice-1.5", "information", "A delivery SIRET cannot be compared without the delivery party's legal SIREN.", "BR-FR-09"));
            if (missingPartySirenClassification)
                issues.Add(new Issue("france-invoice-1.5", "information", "A legal SIREN is not unambiguously available for comparison with a SIRET.", "BR-FR-09"));
            if (ambiguousPartyIdentifier)
                issues.Add(new Issue("france-invoice-1.5", "information", "A SIREN or SIRET identifier is not an unambiguous scalar.", "BR-FR-09"));
            if (ambiguousCode || ambiguousBreakdown)
                issues.Add(new Issue("france-invoice-1.5", "information", "VAT exemption codes or their tax context are ambiguous."));
            if (unknownFranchise)
                issues.Add(new Issue("france-invoice-1.5", "information", "Seller VAT franchise status was not supplied; BR-FR-CO-16 remains unchecked."));
            if (conflictingFranchise)
                issues.Add(new Issue("france-invoice-1.5", "information", "Seller VAT franchise context conflicts with the invoice exemption code."));
            if (type is null)
                issues.Add(new Issue("france-invoice-1.5", "information", "Document type is missing or ambiguous; type-dependent business rules remain unchecked."));
            return new(type is not null && !ambiguousProcessingNotes && !(ambiguousSellerFiscalFields && (sellerInFranchise == true || franchise)) && !missingDeliverySiren && !missingPartySirenClassification && !ambiguousPartyIdentifier && !ambiguousCode && !ambiguousBreakdown && !unknownFranchise && !conflictingFranchise, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            if (issues.Count < 1000)
                issues.Add(new Issue("france-invoice-1.5", "information", "The invoice business check could not be completed."));
            return new(false, issues.AsReadOnly());
        }
    }

    private static XElement? SingleElement(XElement? parent, XName name)
    {
        var elements = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (elements.Length > 1) throw new InvalidDataException("Ambiguous invoice field.");
        return elements.SingleOrDefault();
    }

    private static string? SingleValue(XElement? parent, XName name)
    {
        var field = SingleElement(parent, name);
        if (field?.HasElements == true) throw new InvalidDataException("Invalid invoice field.");
        return (string?)field;
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "error", "The invoice business check could not be completed.")]);
}
