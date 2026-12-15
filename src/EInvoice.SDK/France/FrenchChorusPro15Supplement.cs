// Checks selected French Chorus Pro rules with explicit directory evidence.

using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of selected Chorus Pro checks, including explicit directory-evidence status.</summary>
public sealed record FrenchChorusPro15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Directory requirements for the exact public buyer SIRET, obtained and authenticated by the caller.</summary>
public sealed record FrenchChorusDirectoryEvidence(string BuyerSiret, bool RequiresServiceCode, bool RequiresPurchaseOrder,
    bool RequiresServiceCodeOrPurchaseOrder, IReadOnlySet<string> AllowedServiceCodes)
{
    /// <summary>Public status of the buyer identified by <see cref="BuyerSiret"/>.</summary>
    public bool? BuyerIsPublic { get; init; }
    /// <summary>Activity evidence indexed by the exact seller-agent SIRET.</summary>
    public IReadOnlyDictionary<string, bool>? AgentSiretActivity { get; init; }
    /// <summary>Private status evidence indexed by the exact seller SIRET.</summary>
    public IReadOnlyDictionary<string, bool>? SellerSiretPrivacy { get; init; }
    /// <summary>Activity evidence indexed by the exact seller SIRET.</summary>
    public IReadOnlyDictionary<string, bool>? SellerSiretActivity { get; init; }
    /// <summary>Private status indexed by scheme, colon, and exact seller identifier.</summary>
    public IReadOnlyDictionary<string, bool>? SellerIdentifierPrivacy { get; init; }
    /// <summary>Authenticated IBAN classifications indexed by the exact unmarked UBL account identifier.</summary>
    public IReadOnlyDictionary<string, bool>? AccountIsIban { get; init; }
    /// <summary>Caller-authenticated BIC country codes, including any permitted exceptional codes.</summary>
    public IReadOnlySet<string>? BicCountryCodes { get; init; }
    /// <summary>Authenticated BIC directory membership, keyed by the exact BIC.</summary>
    public IReadOnlyDictionary<string, bool>? BicDirectoryMembership { get; init; }
    /// <summary>Seller VAT identifier selected for each exact 0223 seller identifier when several VAT identifiers occur.</summary>
    public IReadOnlyDictionary<string, string>? SellerVatIdentifierSelection { get; init; }
    /// <summary>Authenticated registry matches keyed by scheme, colon, and exact seller identifier.</summary>
    public IReadOnlyDictionary<string, bool>? SellerIdentifierRegistryMatches { get; init; }
    /// <summary>Caller-authenticated directory membership keyed by the exact buyer endpoint.</summary>
    public IReadOnlyDictionary<string, bool>? BuyerEndpointMembership { get; init; }
}

/// <summary>
/// Checks selected Chorus Pro rules for documents addressed to Chorus Pro.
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
    private static readonly HashSet<string> SellerIdentifierSchemes = new(StringComparer.Ordinal) { "0009", "0223", "0226", "0227", "0228", "0229" };

    public static FrenchChorusPro15Result Check(byte[] xml, bool? endpointListedInDirectory, string? buyerSiren = null) =>
        Check(xml, endpointListedInDirectory, buyerSiren, null);

    public static FrenchChorusPro15Result Check(byte[] xml, bool? endpointListedInDirectory, string? buyerSiren,
        FrenchChorusDirectoryEvidence? directoryEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            string? type, documentId, endpoint;
            IEnumerable<XElement> identifiers, legalIdentifiers, sellerIdentifiers, sellerLegalIdentifiers, sellerVatIds, priorInvoiceIds, contractIds, contractTypes, purchaseOrderIds;
            IEnumerable<XElement> processIds, paymentTerms, sellerContacts, buyerContacts, agentParties, payeeParties, headerReferences;
            IEnumerable<(string Iban, string? Bic)> ibanPayments;
            IEnumerable<string> invoiceNotes;
            var limitedFields = new List<(string Rule, string Value, int Maximum)>();
            void Limit(string rule, IEnumerable<XElement> values, int maximum) =>
                limitedFields.AddRange(values.Select(value => (rule, value.Value, maximum)));
            void LimitAttributes(string rule, IEnumerable<XAttribute> values, int maximum) =>
                limitedFields.AddRange(values.Select(value => (rule, value.Value, maximum)));
            bool sublines, ambiguousPaymentAccount, typeMissingOrAmbiguous, buyerIdentityAmbiguous, sellerIdentityAmbiguous, endpointAmbiguous, ignoredThirdParty;
            int lineCount;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                var document = root.Element(Cii + "ExchangedDocument");
                invoiceNotes = (document?.Elements(Ram + "IncludedNote") ?? []).SelectMany(n => n.Elements(Ram + "Content")).Select(n => n.Value);
                processIds = (root.Element(Cii + "ExchangedDocumentContext")?.Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter") ?? [])
                    .SelectMany(p => p.Elements(Ram + "ID"));
                var types = document?.Elements(Ram + "TypeCode").Take(2).ToArray() ?? [];
                typeMissingOrAmbiguous = root.Elements(Cii + "ExchangedDocument").Skip(1).Any() ||
                    types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value);
                type = typeMissingOrAmbiguous ? null : types[0].Value;
                documentId = (string?)document?.Element(Ram + "ID");
                var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
                var agreement = transaction?.Element(Ram + "ApplicableHeaderTradeAgreement");
                ignoredThirdParty = root.Elements(Cii + "SupplyChainTradeTransaction").Any(t =>
                    t.Elements(Ram + "ApplicableHeaderTradeAgreement").Any(a => a.Elements(Ram + "BuyerAgentTradeParty").Any()) ||
                    t.Elements(Ram + "ApplicableHeaderTradeSettlement").Any(st => st.Elements(Ram + "InvoiceeTradeParty").Any()));
                agentParties = agreement?.Elements(Ram + "SalesAgentTradeParty") ?? [];
                contractIds = (agreement?.Elements(Ram + "ContractReferencedDocument") ?? []).SelectMany(r => r.Elements(Ram + "IssuerAssignedID"));
                contractTypes = (agreement?.Elements(Ram + "ContractReferencedDocument") ?? []).SelectMany(r => r.Elements(Ram + "ReferenceTypeCode"));
                purchaseOrderIds = (agreement?.Elements(Ram + "BuyerOrderReferencedDocument") ?? []).SelectMany(r => r.Elements(Ram + "IssuerAssignedID"));
                priorInvoiceIds = (transaction?.Element(Ram + "ApplicableHeaderTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? [])
                    .Concat((transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                        .SelectMany(line => line.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? []))
                    .SelectMany(reference => reference.Elements(Ram + "IssuerAssignedID"));
                lineCount = transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem").Count() ?? 0;
                var buyer = agreement?.Element(Ram + "BuyerTradeParty");
                buyerIdentityAmbiguous = root.Elements(Cii + "SupplyChainTradeTransaction").Skip(1).Any() ||
                    (transaction?.Elements(Ram + "ApplicableHeaderTradeAgreement").Skip(1).Any() ?? false) ||
                    (agreement?.Elements(Ram + "BuyerTradeParty").Skip(1).Any() ?? false);
                var seller = agreement?.Element(Ram + "SellerTradeParty");
                sellerIdentityAmbiguous = root.Elements(Cii + "SupplyChainTradeTransaction").Skip(1).Any() ||
                    (transaction?.Elements(Ram + "ApplicableHeaderTradeAgreement").Skip(1).Any() ?? false) ||
                    (agreement?.Elements(Ram + "SellerTradeParty").Skip(1).Any() ?? false);
                sellerContacts = seller?.Elements(Ram + "DefinedTradeContact") ?? [];
                buyerContacts = buyer?.Elements(Ram + "DefinedTradeContact") ?? [];
                var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
                ambiguousPaymentAccount = false;
                ibanPayments = (settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans") ?? [])
                    .SelectMany(p => p.Elements(Ram + "PayeePartyCreditorFinancialAccount")
                        .SelectMany(a => a.Elements(Ram + "IBANID"))
                        .Select(id => (id.Value, (string?)p.Element(Ram + "PayeeSpecifiedCreditorFinancialInstitution")?.Element(Ram + "BICID"))));
                headerReferences = settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? [];
                payeeParties = settlement?.Elements(Ram + "PayeeTradeParty") ?? [];
                var additionalReferences = (agreement?.Elements(Ram + "AdditionalReferencedDocument") ?? []).ToArray();
                var delivery = transaction?.Element(Ram + "ApplicableHeaderTradeDelivery");
                Limit("BR-FR-CPRO-30", additionalReferences.Where(r => (string?)r.Element(Ram + "TypeCode") == "916")
                    .SelectMany(r => r.Elements(Ram + "IssuerAssignedID")), 50);
                LimitAttributes("BR-FR-CPRO-41", additionalReferences.Where(r => (string?)r.Element(Ram + "TypeCode") == "916")
                    .SelectMany(r => r.Elements(Ram + "AttachmentBinaryObject")).Attributes("filename"), 50);
                Limit("BR-FR-CPRO-37", (settlement?.Elements(Ram + "PayeeTradeParty") ?? []).SelectMany(p => p.Elements(Ram + "Name")), 99);
                Limit("BR-FR-CPRO-38", (delivery?.Elements(Ram + "ShipToTradeParty") ?? []).SelectMany(p => p.Elements(Ram + "GlobalID")), 20);
                Limit("BR-FR-CPRO-39", (settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans") ?? [])
                    .SelectMany(p => p.Elements(Ram + "PayeePartyCreditorFinancialAccount"))
                    .SelectMany(a => a.Elements(Ram + "IBANID")), 27);
                Limit("BR-FR-CPRO-40", (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeDelivery")).SelectMany(d => d.Elements(Ram + "ShipToTradeParty")).SelectMany(p => p.Elements(Ram + "GlobalID")), 20);
                paymentTerms = (settlement?.Elements(Ram + "SpecifiedTradePaymentTerms") ?? []).SelectMany(p => p.Elements(Ram + "Description"));
                Limit("BR-FR-CPRO-29", (settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Where(t => (string?)t.Element(Ram + "TypeCode") is null or "VAT").SelectMany(t => t.Elements(Ram + "ExemptionReason")), 1024);
                Limit("BR-FR-CPRO-31", (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct")).SelectMany(p => p.Elements(Ram + "Description")), 1024);
                Limit("BR-FR-CPRO-32", (seller?.Elements(Ram + "PostalTradeAddress") ?? []).SelectMany(a => a.Elements(Ram + "LineOne")), 400);
                Limit("BR-FR-CPRO-33", (seller?.Elements(Ram + "PostalTradeAddress") ?? []).SelectMany(a => a.Elements(Ram + "CityName")), 400);
                Limit("BR-FR-CPRO-34", (buyer?.Elements(Ram + "SpecifiedLegalOrganization") ?? []).SelectMany(o => o.Elements(Ram + "TradingBusinessName")), 99);
                Limit("BR-FR-CPRO-36", (seller?.Elements(Ram + "SpecifiedLegalOrganization") ?? []).SelectMany(o => o.Elements(Ram + "TradingBusinessName")), 99);
                Limit("BR-FR-CPRO-43", seller?.Elements(Ram + "Name") ?? [], 99);
                Limit("BR-FR-CPRO-44", buyer?.Elements(Ram + "Name") ?? [], 99);
                sellerIdentifiers = seller?.Elements(Ram + "GlobalID") ?? [];
                sellerLegalIdentifiers = (seller?.Elements(Ram + "SpecifiedLegalOrganization") ?? []).SelectMany(p => p.Elements(Ram + "ID"));
                sellerVatIds = (seller?.Elements(Ram + "SpecifiedTaxRegistration") ?? []).SelectMany(t => t.Elements(Ram + "ID"))
                    .Where(id => (string?)id.Attribute("schemeID") == "VA");
                var communications = buyer?.Elements(Ram + "URIUniversalCommunication").ToArray() ?? [];
                var endpoints = communications.SelectMany(c => c.Elements(Ram + "URIID")).ToArray();
                endpointAmbiguous = buyerIdentityAmbiguous || communications.Length > 1 || endpoints.Length > 1 || endpoints.Any(e => e.HasElements);
                endpoint = endpointAmbiguous ? null : endpoints.FirstOrDefault()?.Value;
                legalIdentifiers = (buyer?.Elements(Ram + "SpecifiedLegalOrganization") ?? []).SelectMany(p => p.Elements(Ram + "ID"));
                identifiers = buyer?.Elements(Ram + "GlobalID") ?? [];
                sublines = (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(l => l.Elements(Ram + "AssociatedDocumentLineDocument"))
                    .Any(l => l.Element(Ram + "ParentLineID") is not null || l.Element(Ram + "LineStatusReasonCode") is not null);
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var types = root.Elements(Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
                typeMissingOrAmbiguous = types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value);
                type = typeMissingOrAmbiguous ? null : types[0].Value;
                invoiceNotes = root.Elements(Cbc + "Note").Select(note => note.Value.Length >= 5 && note.Value[0] == '#' && note.Value[4] == '#' ? note.Value[5..] : note.Value);
                processIds = root.Elements(Cbc + "ProfileID");
                documentId = (string?)root.Element(Cbc + "ID");
                contractIds = root.Elements(Cac + "ContractDocumentReference").SelectMany(r => r.Elements(Cbc + "ID"));
                contractTypes = root.Elements(Cac + "ContractDocumentReference").SelectMany(r => r.Elements(Cbc + "DocumentType"));
                purchaseOrderIds = root.Elements(Cac + "OrderReference").SelectMany(r => r.Elements(Cbc + "ID"));
                priorInvoiceIds = root.Elements(Cac + "BillingReference")
                    .Concat(root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                        .SelectMany(line => line.Elements(Cac + "BillingReference")))
                    .SelectMany(reference => reference.Elements(Cac + "InvoiceDocumentReference"))
                    .SelectMany(reference => reference.Elements(Cbc + "ID"));
                lineCount = root.Elements().Count(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine");
                var buyer = root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party");
                buyerIdentityAmbiguous = root.Elements(Cac + "AccountingCustomerParty").Skip(1).Any() ||
                    (root.Element(Cac + "AccountingCustomerParty")?.Elements(Cac + "Party").Skip(1).Any() ?? false);
                ignoredThirdParty = root.Elements(Cac + "AccountingCustomerParty").SelectMany(c => c.Elements(Cac + "Party"))
                    .Any(p => p.Elements(Cac + "AgentParty").Any() || p.Elements(Cac + "ServiceProviderParty").SelectMany(service => service.Elements(Cac + "Party")).Any());
                var seller = root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party");
                sellerIdentityAmbiguous = root.Elements(Cac + "AccountingSupplierParty").Skip(1).Any() ||
                    (root.Element(Cac + "AccountingSupplierParty")?.Elements(Cac + "Party").Skip(1).Any() ?? false);
                agentParties = seller?.Elements(Cac + "AgentParty") ?? [];
                payeeParties = root.Elements(Cac + "PayeeParty");
                // BG-3 is the BillingReference group itself. Its nested document
                // cardinality and contents are checked by the schema/profile rules.
                headerReferences = root.Elements(Cac + "BillingReference");
                sellerContacts = seller?.Elements(Cac + "Contact") ?? [];
                buyerContacts = buyer?.Elements(Cac + "Contact") ?? [];
                paymentTerms = root.Elements(Cac + "PaymentTerms").SelectMany(p => p.Elements(Cbc + "Note"));
                bool IsUnmarkedAccount(XElement id) => id.Attribute("schemeID") is null && !string.IsNullOrWhiteSpace(id.Value);
                bool HasAccountEvidence(XElement id) => directoryEvidence?.AccountIsIban is not null && directoryEvidence.AccountIsIban.ContainsKey(id.Value);
                ambiguousPaymentAccount = root.Elements(Cac + "PaymentMeans").SelectMany(p => p.Elements(Cac + "PayeeFinancialAccount"))
                    .SelectMany(a => a.Elements(Cbc + "ID")).Any(id => IsUnmarkedAccount(id) && !HasAccountEvidence(id));
                ibanPayments = root.Elements(Cac + "PaymentMeans").SelectMany(p => p.Elements(Cac + "PayeeFinancialAccount"))
                    .SelectMany(a => a.Elements(Cbc + "ID").Where(id => (string?)id.Attribute("schemeID") == "IBAN" ||
                            (IsUnmarkedAccount(id) && directoryEvidence?.AccountIsIban is not null && directoryEvidence.AccountIsIban.TryGetValue(id.Value, out var isIban) && isIban))
                        .Select(id => (id.Value, (string?)a.Element(Cac + "FinancialInstitutionBranch")?.Element(Cbc + "ID"))));
                var additionalReferences = root.Elements(Cac + "AdditionalDocumentReference").ToArray();
                Limit("BR-FR-CPRO-30", additionalReferences.Where(r => (string?)r.Element(Cbc + "DocumentTypeCode") != "130")
                    .SelectMany(r => r.Elements(Cbc + "ID")), 50);
                LimitAttributes("BR-FR-CPRO-41", additionalReferences.Where(r => (string?)r.Element(Cbc + "DocumentTypeCode") != "130")
                    .SelectMany(r => r.Elements(Cac + "Attachment")).SelectMany(a => a.Elements(Cbc + "EmbeddedDocumentBinaryObject")).Attributes("filename"), 50);
                Limit("BR-FR-CPRO-37", root.Elements(Cac + "PayeeParty").SelectMany(p => p.Elements(Cac + "PartyName")).SelectMany(p => p.Elements(Cbc + "Name")), 99);
                Limit("BR-FR-CPRO-38", root.Elements(Cac + "Delivery").SelectMany(d => d.Elements(Cac + "DeliveryLocation")).SelectMany(l => l.Elements(Cbc + "ID")), 20);
                Limit("BR-FR-CPRO-39", root.Elements(Cac + "PaymentMeans").SelectMany(p => p.Elements(Cac + "PayeeFinancialAccount")).SelectMany(a => a.Elements(Cbc + "ID")), 27);
                Limit("BR-FR-CPRO-40", root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").SelectMany(l => l.Elements(Cac + "Delivery")).SelectMany(d => d.Elements(Cac + "DeliveryLocation")).SelectMany(l => l.Elements(Cbc + "ID")), 20);
                Limit("BR-FR-CPRO-29", root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal"))
                    .SelectMany(t => t.Elements(Cac + "TaxCategory"))
                    .Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is null or "VAT")
                    .SelectMany(t => t.Elements(Cbc + "TaxExemptionReason")), 1024);
                Limit("BR-FR-CPRO-31", root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cbc + "Description")), 1024);
                Limit("BR-FR-CPRO-32", (seller?.Elements(Cac + "PostalAddress") ?? []).SelectMany(a => a.Elements(Cbc + "StreetName")), 400);
                Limit("BR-FR-CPRO-33", (seller?.Elements(Cac + "PostalAddress") ?? []).SelectMany(a => a.Elements(Cbc + "CityName")), 400);
                Limit("BR-FR-CPRO-34", (buyer?.Elements(Cac + "PartyName") ?? []).SelectMany(p => p.Elements(Cbc + "Name")), 99);
                Limit("BR-FR-CPRO-36", (seller?.Elements(Cac + "PartyName") ?? []).SelectMany(p => p.Elements(Cbc + "Name")), 99);
                Limit("BR-FR-CPRO-43", (seller?.Elements(Cac + "PartyLegalEntity") ?? []).SelectMany(p => p.Elements(Cbc + "RegistrationName")), 99);
                Limit("BR-FR-CPRO-44", (buyer?.Elements(Cac + "PartyLegalEntity") ?? []).SelectMany(p => p.Elements(Cbc + "RegistrationName")), 99);
                sellerIdentifiers = (seller?.Elements(Cac + "PartyIdentification") ?? []).SelectMany(p => p.Elements(Cbc + "ID"));
                sellerLegalIdentifiers = (seller?.Elements(Cac + "PartyLegalEntity") ?? []).SelectMany(p => p.Elements(Cbc + "CompanyID"));
                sellerVatIds = (seller?.Elements(Cac + "PartyTaxScheme") ?? [])
                    .Where(t => (string?)t.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") == "VAT")
                    .SelectMany(t => t.Elements(Cbc + "CompanyID"));
                var endpoints = buyer?.Elements(Cbc + "EndpointID").ToArray() ?? [];
                endpointAmbiguous = buyerIdentityAmbiguous || endpoints.Length > 1 || endpoints.Any(e => e.HasElements);
                endpoint = endpointAmbiguous ? null : endpoints.FirstOrDefault()?.Value;
                legalIdentifiers = (buyer?.Elements(Cac + "PartyLegalEntity") ?? []).SelectMany(p => p.Elements(Cbc + "CompanyID"));
                identifiers = (buyer?.Elements(Cac + "PartyIdentification") ?? []).SelectMany(p => p.Elements(Cbc + "ID"));
                sublines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine")
                    .SelectMany(l => l.Elements(Cac + "BillingReference"))
                    .Any(r => !string.IsNullOrWhiteSpace(documentId) && (string?)r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == documentId &&
                        (r.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is not null || r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode") is not null));
            }
            else return Incomplete();
            // A directory result for another endpoint cannot establish membership
            // of the endpoint captured in this invoice.
            if (directoryEvidence?.BuyerEndpointMembership is { } membership)
                endpointListedInDirectory = !endpointAmbiguous && !string.IsNullOrWhiteSpace(endpoint) &&
                    membership.TryGetValue(endpoint, out var listed) ? listed : null;
            var allIdentifiers = identifiers.ToArray();
            var routingAmbiguous = allIdentifiers.Any(i => (string?)i.Attribute("schemeID") == "0224" && i.HasElements);
            var siretAmbiguous = allIdentifiers.Any(i => (string?)i.Attribute("schemeID") == "0009" && i.HasElements);
            var routing = allIdentifiers.Where(i => (string?)i.Attribute("schemeID") == "0224" && !i.HasElements).Select(i => i.Value).ToArray();
            var siret = allIdentifiers.Where(i => (string?)i.Attribute("schemeID") == "0009" && !i.HasElements).Select(i => i.Value).ToArray();
            var legalIds = legalIdentifiers.ToArray();
            var suppliedSirenValid = buyerSiren is null || (buyerSiren.Length == 9 && buyerSiren.All(c => c is >= '0' and <= '9'));
            var sirens = legalIds.Where(i => !i.HasElements && !string.IsNullOrWhiteSpace(i.Value) &&
                ((string?)i.Attribute("schemeID") == "0002" || (buyerSiren is not null && suppliedSirenValid && i.Attribute("schemeID") is null && i.Value == buyerSiren)))
                .Select(i => i.Value).ToArray();
            var sirenBound = !legalIds.Any(i => i.HasElements && ((string?)i.Attribute("schemeID") == "0002" ||
                (buyerSiren is not null && i.Attribute("schemeID") is null))) && sirens.Length == 1 && suppliedSirenValid && (buyerSiren is null || sirens[0] == buyerSiren);
            var complete = !routingAmbiguous && !siretAmbiguous && routing.Length <= 1 && siret.Length <= 1 && sirenBound && !typeMissingOrAmbiguous && !buyerIdentityAmbiguous && !endpointAmbiguous;
            var issues = new List<Issue>();
            void Add(string rule, string message) => issues.Add(new Issue("france-chorus-pro-1.5", "error", message, rule));
            if (ignoredThirdParty)
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "Chorus Pro ignores buyer-agent and invoicee blocks when supplied.", "BR-FR-CPRO-16"));
            if (typeMissingOrAmbiguous)
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The invoice type is missing or ambiguous; type-dependent Chorus Pro checks are incomplete."));
            if (processIds.Any(id => id.Value == "S5")) Add("BR-FR-CPRO-24", "The S5 billing process is not accepted by Chorus Pro.");
            if (processIds.Any(id => id.Value is "B8" or "M8" or "S8")) Add("BR-FR-CPRO-47", "Multi-seller billing processes are not accepted by Chorus Pro.");
            var paymentNotes = paymentTerms.ToArray();
            if (paymentNotes.Length > 1) Add("BR-FR-CPRO-25", "Only one payment condition is permitted by Chorus Pro.");
            if (sellerContacts.Skip(1).Any()) Add("BR-FR-CPRO-26", "Only one seller contact is permitted by Chorus Pro.");
            if (buyerContacts.Skip(1).Any()) Add("BR-FR-CPRO-27", "Only one buyer contact is permitted by Chorus Pro.");
            if (headerReferences.Skip(1).Any()) Add("BR-FR-CPRO-20", "Only one previous invoice reference is permitted by Chorus Pro.");
            if (agentParties.SelectMany(p => p.Elements(root.Name == Cii + "CrossIndustryInvoice" ? Ram + "DefinedTradeContact" : Cac + "Contact")).Skip(1).Any())
                Add("BR-FR-CPRO-28", "Only one seller-agent contact is permitted by Chorus Pro.");
            if (invoiceNotes.Any(note => FrenchBoundedXml.ExceedsCharacterLimit(note, 1024)))
                Add("BR-FR-CPRO-42", "An invoice note exceeds the Chorus Pro limit of 1024 characters.");
            foreach (var (iban, bic) in ibanPayments)
            {
                if (iban.Length != 27) Add("BR-FR-CPRO-48", "A Chorus Pro IBAN must have 27 characters.");
                if (bic is null) continue;
                if (bic.Length is not (8 or 11) || bic.Any(c => !char.IsAsciiLetterOrDigit(c)) ||
                    bic.Take(6).Any(c => !char.IsAsciiLetter(c)))
                {
                    Add("BR-FR-CPRO-49", "A BIC accompanying an IBAN must contain 8 or 11 characters, with letters in the bank and country-code positions.");
                    continue;
                }
                if (directoryEvidence?.BicCountryCodes is null)
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated BIC country codes were not supplied.", "BR-FR-CPRO-49"));
                }
                else if (!directoryEvidence.BicCountryCodes.Contains(bic.Substring(4, 2)))
                    Add("BR-FR-CPRO-49", "The BIC country code is not in the supplied country-code list.");
                if (directoryEvidence?.BicDirectoryMembership is null || !directoryEvidence.BicDirectoryMembership.TryGetValue(bic, out var registered))
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated directory evidence for the exact BIC was not supplied.", "BR-FR-CPRO-49"));
                }
                else if (!registered) Add("BR-FR-CPRO-49", "The BIC is not present in the authenticated directory.");
            }
            if (ambiguousPaymentAccount)
            {
                complete = false;
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The UBL payment account does not explicitly identify whether it is an IBAN; IBAN-specific checks remain incomplete."));
            }
            void CheckThirdParty(XElement party, string rule)
            {
                var ciiParty = root.Name == Cii + "CrossIndustryInvoice";
                var privateIds = (ciiParty ? party.Elements(Ram + "GlobalID") :
                    party.Elements(Cac + "PartyIdentification").SelectMany(p => p.Elements(Cbc + "ID"))).ToArray();
                var legalIds = (ciiParty ? party.Elements(Ram + "SpecifiedLegalOrganization").SelectMany(o => o.Elements(Ram + "ID")) :
                    party.Elements(Cac + "PartyLegalEntity").SelectMany(o => o.Elements(Cbc + "CompanyID"))).ToArray();
                var unmarkedLegal = legalIds.Any(id => !string.IsNullOrWhiteSpace(id.Value) && id.Attribute("schemeID") is null);
                var sirens = legalIds.Where(id => (string?)id.Attribute("schemeID") == "0002" && !string.IsNullOrWhiteSpace(id.Value)).ToArray();
                if (rule == "BR-FR-CPRO-18" && !buyerIdentityAmbiguous && !siretAmbiguous && processIds.Any(id => id.Value is "S3" or "S5" or "S6") &&
                    privateIds.Any(id => (string?)id.Attribute("schemeID") == "0009" && !string.IsNullOrWhiteSpace(id.Value) && siret.Contains(id.Value, StringComparer.Ordinal)))
                    Add("BR-FR-CPRO-45", "The seller agent's SIRET must differ from the buyer's SIRET.");
                if (rule == "BR-FR-CPRO-18" && processIds.Any(id => id.Value is "S3" or "S5" or "S6") &&
                    privateIds.Any(id => (string?)id.Attribute("schemeID") == "0009" && id.Value == "11000201100044"))
                    Add("BR-FR-CPRO-46", "The seller agent must not use the Chorus Pro government entity's SIRET.");
                if (rule == "BR-FR-CPRO-18")
                {
                    foreach (var agentSiret in privateIds.Where(id => (string?)id.Attribute("schemeID") == "0009" && !string.IsNullOrWhiteSpace(id.Value)))
                    {
                        if (directoryEvidence?.AgentSiretActivity is null || !directoryEvidence.AgentSiretActivity.TryGetValue(agentSiret.Value, out var active))
                        {
                            complete = false;
                            issues.Add(new Issue("france-chorus-pro-1.5", "information", "Seller-agent SIRET activity evidence was not supplied.", "BR-FR-CPRO-22"));
                        }
                        else if (!active) Add("BR-FR-CPRO-22", "The seller agent's SIRET is not active in Chorus Pro.");
                    }
                }
                if (unmarkedLegal || sirens.Length > 1)
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "A third party's legal identifier scheme is missing or ambiguous.", rule));
                    return;
                }
                if (sirens.Length == 1)
                {
                    if (!privateIds.Any(id => (string?)id.Attribute("schemeID") == "0009" && id.Value.Length == 14 &&
                        sirens[0].Value.Length == 9 && id.Value.StartsWith(sirens[0].Value, StringComparison.Ordinal)))
                        Add(rule, "A third party with a SIREN requires a matching SIRET identifier.");
                }
                else if (!privateIds.Any(id => !string.IsNullOrWhiteSpace(id.Value) &&
                    (string?)id.Attribute("schemeID") is "0223" or "0226" or "0227" or "0228" or "0229"))
                    Add(rule, "A third party without a SIREN requires an accepted alternative identifier.");
                if (rule == "BR-FR-CPRO-18" && processIds.Any(id => id.Value is "S3" or "S6") &&
                    (sirens.Length != 1 || !privateIds.Any(id => (string?)id.Attribute("schemeID") == "0009" && !string.IsNullOrWhiteSpace(id.Value))))
                    Add("BR-FR-CPRO-21", "The billing process requires the seller agent's SIREN and SIRET.");
            }
            foreach (var payee in payeeParties) CheckThirdParty(payee, "BR-FR-CPRO-17");
            foreach (var agent in agentParties) CheckThirdParty(agent, "BR-FR-CPRO-18");
            if (processIds.Any(id => id.Value is "S3" or "S6") && !agentParties.Any())
                Add("BR-FR-CPRO-21", "The billing process requires a seller agent.");
            if (processIds.Any(id => id.Value == "S3"))
            {
                if (buyerIdentityAmbiguous || siretAmbiguous || siret.Length != 1 || string.IsNullOrWhiteSpace(siret[0]) || directoryEvidence is null || directoryEvidence.BuyerSiret != siret[0] || directoryEvidence.BuyerIsPublic is null)
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "Public status evidence for the exact buyer SIRET was not supplied.", "BR-FR-CPRO-23"));
                }
                else if (directoryEvidence.BuyerIsPublic == false) Add("BR-FR-CPRO-23", "An S3 invoice requires a public buyer.");
            }
            Limit("BR-FR-CPRO-35", paymentNotes, 1024);
            foreach (var field in limitedFields.Where(field => FrenchBoundedXml.ExceedsCharacterLimit(field.Value, field.Maximum)).DistinctBy(field => field.Rule))
                Add(field.Rule, $"A field exceeds its Chorus Pro limit of {field.Maximum} characters.");
            var sellerIds = sellerIdentifiers.ToArray();
            sellerIdentityAmbiguous |= sellerIds.Any(id => id.HasElements) || sellerLegalIdentifiers.Any(id => id.HasElements) ||
                sellerVatIds.Any(id => id.HasElements);
            if (sellerIdentityAmbiguous)
            {
                complete = false;
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The seller or a seller identifier is ambiguous; seller identifier checks are incomplete.", "BR-FR-CPRO-03"));
            }
            if (!sellerIdentityAmbiguous && !buyerIdentityAmbiguous && routing.Contains("FACTURES_PUBLIQUES", StringComparer.Ordinal))
            {
                var candidates = sellerIds.Where(id => SellerIdentifierSchemes.Contains((string?)id.Attribute("schemeID") ?? "") && !string.IsNullOrWhiteSpace(id.Value))
                    .Select(id => (Scheme: (string)id.Attribute("schemeID")!, Id: id.Value)).Distinct().ToArray();
                var privacy = new List<bool>();
                foreach (var candidate in candidates)
                {
                    var value = false;
                    if (directoryEvidence?.SellerIdentifierPrivacy?.TryGetValue(candidate.Scheme + ":" + candidate.Id, out value) == true ||
                        (candidate.Scheme == "0009" && directoryEvidence?.SellerSiretPrivacy?.TryGetValue(candidate.Id, out value) == true))
                        privacy.Add(value);
                }
                if (privacy.Contains(true)) Add("BR-FR-CPRO-50", "A private seller cannot use the FACTURES_PUBLIQUES buyer service.");
                else if (candidates.Length == 0 || privacy.Count != candidates.Length)
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated private-status evidence for the exact seller identifiers was not supplied.", "BR-FR-CPRO-50"));
                }
            }
            var vatIds = sellerVatIds.Where(id => !string.IsNullOrWhiteSpace(id.Value)).Select(id => id.Value).Distinct(StringComparer.Ordinal).ToArray();
            var contractTypeValues = contractTypes.Select(typeCode => typeCode.Value).ToArray();
            if (contractTypeValues.Any(value => value is not ("CT" or "GC")))
                Add("BR-FR-CPRO-01", "A Chorus Pro contract type must be CT or GC.");
            if (!sellerIdentityAmbiguous && !sellerIds.Any(id => !string.IsNullOrWhiteSpace(id.Value) && SellerIdentifierSchemes.Contains((string?)id.Attribute("schemeID") ?? "")))
                Add("BR-FR-CPRO-03", "A seller private identifier with an accepted Chorus Pro scheme is required.");
            foreach (var sellerId in sellerIdentityAmbiguous ? Array.Empty<XElement>() : sellerIds)
            {
                var scheme = (string?)sellerId.Attribute("schemeID");
                var length = sellerId.Value.Count(c => !char.IsLowSurrogate(c));
                if (scheme == "0223" && length >= 18)
                    Add("BR-FR-CPRO-04", "An EU seller private identifier must be shorter than 18 characters.");
                if (scheme == "0223" && vatIds.Length <= 1 && (vatIds.Length == 0 || sellerId.Value != vatIds[0]))
                    Add("BR-FR-CPRO-04", "The EU seller private identifier must match the seller VAT identifier.");
                if (scheme == "0223" && vatIds.Length > 1)
                {
                    if (directoryEvidence?.SellerVatIdentifierSelection is null ||
                        !directoryEvidence.SellerVatIdentifierSelection.TryGetValue(sellerId.Value, out var selectedVat) ||
                        !vatIds.Contains(selectedVat, StringComparer.Ordinal))
                    {
                        complete = false;
                        issues.Add(new Issue("france-chorus-pro-1.5", "information", "The seller VAT identifier is ambiguous or its selection is not present in the invoice.", "BR-FR-CPRO-04"));
                    }
                    else if (sellerId.Value != selectedVat)
                        Add("BR-FR-CPRO-04", "The EU seller private identifier must match the selected seller VAT identifier.");
                }
                if (scheme == "0227" && length >= 18)
                    Add("BR-FR-CPRO-05", "A non-EU seller private identifier must be shorter than 18 characters.");
                if (scheme == "0228" && (length < 9 || length > 10))
                    Add("BR-FR-CPRO-06", "A RIDET seller identifier must contain 9 or 10 characters.");
                if (scheme == "0229" && (length < 9 || length > 10))
                    Add("BR-FR-CPRO-07", "A TAHITI seller identifier must contain 9 or 10 characters.");
                if (scheme == "0226" && (length < 10 || length > 80 || sellerId.Value.Take(10).Any(c => c is < '0' or > '9') ||
                    !OnlyLetters(sellerId.Value[10..])))
                    Add("BR-FR-CPRO-08", "An individual seller identifier must start with ten digits followed by letters and contain at most 80 characters.");
                if (scheme is "0226" or "0227" or "0228" or "0229")
                {
                    var rule = scheme == "0226" ? "BR-FR-CPRO-08" : scheme == "0227" ? "BR-FR-CPRO-05" : scheme == "0228" ? "BR-FR-CPRO-06" : "BR-FR-CPRO-07";
                    var key = scheme + ":" + sellerId.Value;
                    if (directoryEvidence?.SellerIdentifierRegistryMatches is null || !directoryEvidence.SellerIdentifierRegistryMatches.TryGetValue(key, out var matchesRegistry))
                    {
                        complete = false;
                        issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated evidence for the exact seller identifier was not supplied.", rule));
                    }
                    else if (!matchesRegistry) Add(rule, "The seller identifier does not match the authenticated registry evidence.");
                }
            }
            if (!sellerIdentityAmbiguous && sellerLegalIdentifiers.Any(id => (string?)id.Attribute("schemeID") == "0002" && !string.IsNullOrWhiteSpace(id.Value)))
            {
                var sellerSirets = sellerIds.Where(id => (string?)id.Attribute("schemeID") == "0009" && !string.IsNullOrWhiteSpace(id.Value)).Select(id => id.Value).Distinct(StringComparer.Ordinal).ToArray();
                if (sellerSirets.Length == 0) Add("BR-FR-CPRO-09", "A seller with a SIREN must also provide a SIRET private identifier.");
                foreach (var sellerSiret in sellerSirets)
                {
                    var active = false;
                    if (directoryEvidence?.SellerSiretActivity?.TryGetValue(sellerSiret, out active) != true)
                    {
                        complete = false;
                        issues.Add(new Issue("france-chorus-pro-1.5", "information", "Seller SIRET activity evidence was not supplied.", "BR-FR-CPRO-09"));
                    }
                    else if (!active) Add("BR-FR-CPRO-09", "The seller's SIRET is not active in Chorus Pro.");
                }
            }
            if ((documentId?.Count(c => !char.IsLowSurrogate(c)) ?? 0) > 20 || priorInvoiceIds.Any(id => id.Value.Count(c => !char.IsLowSurrogate(c)) > 20))
                Add("BR-FR-CPRO-02", "Invoice and preceding invoice identifiers must not exceed 20 characters for Chorus Pro.");
            var buyerSiretPresent = allIdentifiers.Any(id => (string?)id.Attribute("schemeID") == "0009" &&
                !id.HasElements && !string.IsNullOrWhiteSpace(id.Value));
            if (buyerIdentityAmbiguous || (!buyerSiretPresent && allIdentifiers.Any(id =>
                (string?)id.Attribute("schemeID") == "0009" && id.HasElements)))
            {
                complete = false;
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The buyer or its private identifier is ambiguous.", "BR-FR-CPRO-10"));
            }
            else if (!buyerSiretPresent)
                Add("BR-FR-CPRO-10", "A public buyer private identifier with SIRET scheme 0009 is required.");
            else if (!buyerIdentityAmbiguous && !siretAmbiguous && siret.Length == 1 &&
                (siret[0].Length != 14 || siret[0].Any(character => character is < '0' or > '9')))
                Add("BR-FR-CPRO-10", "A buyer SIRET must contain exactly 14 digits.");
            if (buyerIdentityAmbiguous || siretAmbiguous || directoryEvidence is null || siret.Length != 1 || siret[0].Length != 14 || !siret[0].All(char.IsAsciiDigit) ||
                siret[0] != directoryEvidence.BuyerSiret)
            {
                complete = false;
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated directory requirements for the exact buyer SIRET were not supplied."));
            }
            else
            {
                var service = routing.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
                var orders = purchaseOrderIds.ToArray();
                var hasOrder = orders.Any(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value));
                var orderAmbiguous = orders.Length > 1 || orders.Any(id => id.HasElements);
                if (orderAmbiguous && (directoryEvidence.RequiresPurchaseOrder || directoryEvidence.RequiresServiceCodeOrPurchaseOrder))
                {
                    complete = false;
                    issues.Add(new Issue("france-chorus-pro-1.5", "information", "The purchase order reference is ambiguous; dependent directory checks are incomplete."));
                }
                if (directoryEvidence.RequiresServiceCode && !routingAmbiguous && routing.Length <= 1)
                {
                    if (service.Length == 0)
                        Add("BR-FR-CPRO-11", "The buyer requires a service code listed for its SIRET.");
                    else if (directoryEvidence.AllowedServiceCodes is null)
                    {
                        complete = false;
                        issues.Add(new Issue("france-chorus-pro-1.5", "information", "Authenticated service codes for the buyer SIRET were not supplied.", "BR-FR-CPRO-11"));
                    }
                    else if (!directoryEvidence.AllowedServiceCodes.Any(code => service.Contains(code, StringComparer.Ordinal)))
                        Add("BR-FR-CPRO-11", "The buyer requires a service code listed for its SIRET.");
                }
                if (directoryEvidence.RequiresPurchaseOrder && !hasOrder && !orderAmbiguous)
                    Add("BR-FR-CPRO-12", "The buyer requires a purchase order reference.");
                if (directoryEvidence.RequiresServiceCodeOrPurchaseOrder && !routingAmbiguous && service.Length == 0 && !hasOrder && !orderAmbiguous)
                    Add("BR-FR-CPRO-13", "The buyer requires a service code or purchase order reference.");
            }
            if (contractIds.Any(id => id.Value.Count(c => !char.IsLowSurrogate(c)) > 50))
                Add("BR-FR-CPRO-14", "The contract reference must not exceed 50 characters.");
            if (purchaseOrderIds.Any(id => id.Value.Count(c => !char.IsLowSurrogate(c)) > 50))
                Add("BR-FR-CPRO-15", "The purchase order reference must not exceed 50 characters.");
            if (lineCount >= 1_000_000) Add("BR-FR-CPRO-19", "A Chorus Pro invoice must contain fewer than one million invoice lines.");
            if (type is not null && UnsupportedTypes.Contains(type)) Add("BR-FR-CPRO-51", "This self-billing invoice type is not accepted by Chorus Pro under the selected rule edition.");
            if (sublines) Add("BR-FR-CPRO-52", "Invoice sub-lines or line grouping are not accepted by Chorus Pro under the selected rule edition.");
            if (endpointAmbiguous)
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The buyer endpoint is ambiguous; endpoint and directory checks remain incomplete.", "BR-FR-CPRO-54"));
            else if (string.IsNullOrWhiteSpace(endpoint) || endpointListedInDirectory == false) Add("BR-FR-CPRO-54", "A public buyer endpoint present in the platform directory is required.");
            if (!endpointAmbiguous && string.IsNullOrWhiteSpace(endpoint) && !routingAmbiguous &&
                routing.Any(value => !string.IsNullOrWhiteSpace(value)))
                Add("BR-FR-CPRO-53", "A routing code requires an endpoint in SIREN_SIRET_routing format.");
            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                if (sirenBound && (endpoint.Length < 9 || endpoint[..9] != sirens[0])) Add("BR-FR-CPRO-55", "The endpoint must begin with the buyer SIREN.");
                if (!siretAmbiguous && siret.Length <= 1 && (endpoint.Length < 24 || siret.Length != 1 || endpoint.Substring(10, 14) != siret[0])) Add("BR-FR-CPRO-56", "The endpoint must include the buyer SIRET in the specified position.");
                var endpointRouting = endpoint.Length > 24 ? endpoint.Length > 25 ? endpoint[25..] : "" : null;
                if (!routingAmbiguous && routing.Length == 1 && (string.IsNullOrWhiteSpace(routing[0]) || endpointRouting is null ||
                    endpoint.Length < 26 || endpoint[9] != '_' || endpoint[24] != '_' || endpointRouting != routing[0]))
                    Add("BR-FR-CPRO-53", "The endpoint must use the SIREN_SIRET_routing format and match the buyer routing code.");
                if (!routingAmbiguous && routing.Length <= 1 && endpoint.Length > 24 && (routing.Length != 1 || string.IsNullOrWhiteSpace(routing[0]) || endpointRouting != routing[0])) Add("BR-FR-CPRO-57", "The endpoint suffix must match the buyer routing code.");
            }
            if (routingAmbiguous || siretAmbiguous || routing.Length > 1 || siret.Length > 1 || !sirenBound)
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "The buyer SIREN is missing or ambiguous, or the routing code or SIRET is ambiguous."));
            if (endpointListedInDirectory is null && !string.IsNullOrWhiteSpace(endpoint))
            {
                issues.Add(new Issue("france-chorus-pro-1.5", "information", "Directory membership was not supplied; CPRO-54 remains unchecked.", "BR-FR-CPRO-54"));
                complete = false;
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            // DOM limits can prevent the remaining rules from being assessed. A separate
            // bounded pass may still establish the line-count violation independently.
            var lineViolation = CountLinesStreaming(xml);
            return lineViolation == true
                ? new(false, [new Issue("france-chorus-pro-1.5", "error", "A Chorus Pro invoice must contain fewer than one million invoice lines.", "BR-FR-CPRO-19"),
                    new Issue("france-chorus-pro-1.5", "information", "The remaining Chorus Pro checks could not be completed.")])
                : Incomplete();
        }
    }

    /// <summary>Checks using explicitly bounded XML input limits.</summary>
    public static FrenchChorusPro15Result Check(byte[] xml, bool? endpointListedInDirectory, string? buyerSiren,
        FrenchChorusDirectoryEvidence? directoryEvidence, XmlInputLimits limits)
    {
        using var scope = FrenchBoundedXml.UseLimits(limits);
        return Check(xml, endpointListedInDirectory, buyerSiren, directoryEvidence);
    }

    private static bool? CountLinesStreaming(byte[] xml)
    {
        // Unlike the DOM pass this uses constant memory, but it still has byte,
        // character, depth and node limits and must read a well-formed document.
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return null;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = FrenchBoundedXml.Limits.MaxCharacters };
            using var input = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(input, settings);
            var nodes = 0L;
            var lines = 0;
            var transactions = 0;
            var ciiTransaction = false;
            string? format = null;
            while (reader.Read())
            {
                nodes += 1L + reader.AttributeCount;
                if (nodes > 4_000_000 || reader.Depth > 128) return null;
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1 && reader.LocalName == "SupplyChainTradeTransaction" && reader.NamespaceURI == Cii.NamespaceName)
                    ciiTransaction = false;
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.Depth == 0)
                {
                    format = reader.NamespaceURI == Cii.NamespaceName && reader.LocalName == "CrossIndustryInvoice" ? "cii" :
                        reader.NamespaceURI == "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" && reader.LocalName == "Invoice" ? "ubl-invoice" :
                        reader.NamespaceURI == "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2" && reader.LocalName == "CreditNote" ? "ubl-credit" : null;
                    if (format is null) return null;
                }
                else if (format == "cii" && reader.Depth == 1 && reader.NamespaceURI == Cii.NamespaceName && reader.LocalName == "SupplyChainTradeTransaction")
                {
                    if (++transactions > 1) return null;
                    ciiTransaction = !reader.IsEmptyElement;
                }
                else if ((format == "cii" && ciiTransaction && reader.Depth == 2 && reader.NamespaceURI == Ram.NamespaceName && reader.LocalName == "IncludedSupplyChainTradeLineItem") ||
                    (reader.Depth == 1 && reader.NamespaceURI == Cac.NamespaceName &&
                        ((format == "ubl-invoice" && reader.LocalName == "InvoiceLine") || (format == "ubl-credit" && reader.LocalName == "CreditNoteLine"))))
                    lines++;
            }
            return format is null || (format == "cii" && transactions != 1) ? null : lines >= 1_000_000;
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return null; }
    }

    private static bool OnlyLetters(string value)
    {
        foreach (var rune in value.EnumerateRunes())
            if (!Rune.IsLetter(rune)) return false;
        return true;
    }

    private static FrenchChorusPro15Result Incomplete() => new(false, [new Issue("france-chorus-pro-1.5", "error", "The Chorus Pro checks could not be completed.")]);
}
