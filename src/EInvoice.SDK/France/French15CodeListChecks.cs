// Checks selected invoice and CDAR code fields against an explicitly trusted AFNOR 1.5 list descriptor.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of selected local code-list checks; this is not complete invoice validation.</summary>
public sealed record French15CodeListCheckResult(bool Complete, string DescriptorSha256, IReadOnlyList<Issue> Issues);

/// <summary>Checks selected invoice code fields against a caller-provided AFNOR 1.5 descriptor.</summary>
public static class French15CodeListChecks
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Cdar = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private const string ExtendedCtcProfile = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXExtendedProfile = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static French15CodeListCheckResult Check(byte[] xml, French15CodeLists lists, bool? rejectedAtEmission = null) =>
        Check(xml, lists, rejectedAtEmission, null);

    /// <summary>Also accepts independently authenticated evidence bound to historical reason details.</summary>
    public static French15CodeListCheckResult Check(byte[] xml, French15CodeLists lists, bool? rejectedAtEmission, FrenchCdar15ReasonEvidence? reasonEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(lists);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var profile = root.Name == Cii + "CrossIndustryInvoice"
                ? (string?)root.Element(Cii + "ExchangedDocumentContext")?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID")
                : (string?)root.Element(Cbc + "CustomizationID");
            var extendedInvoice = profile == ExtendedCtcProfile || (root.Name == Cii + "CrossIndustryInvoice" && profile == FacturXExtendedProfile);
            var items = new List<(string List, XObject Node, string Value)>();
            var unavailableContexts = new HashSet<string>(StringComparer.Ordinal);
            void Add(string name, IEnumerable<XElement> elements)
            {
                foreach (var element in elements) items.Add((name, element, element.Value));
            }
            void AddAttributes(string name, IEnumerable<XAttribute> attributes)
            {
                foreach (var attribute in attributes) items.Add((name, attribute, attribute.Value));
            }
            bool IsVat(IEnumerable<XElement> typeElements, bool hasDependentCodes)
            {
                var types = typeElements.Take(2).ToArray();
                if (types.Length == 0) return true; // Existing unqualified VAT mapping.
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value))
                {
                    if (hasDependentCodes) unavailableContexts.Add("tax type for VAT code lists");
                    return false;
                }
                return types[0].Value == "VAT";
            }
            bool IsMappedVat(XElement tax, bool isCii)
            {
                if (FrenchInvoice15VatExemptionMapping.TryMappedVat(tax, isCii, out var isVat)) return isVat;
                if (tax.Elements(isCii ? Ram + "CategoryCode" : Cbc + "ID").Any() ||
                    tax.Elements(isCii ? Ram + "ExemptionReasonCode" : Cbc + "TaxExemptionReasonCode").Any())
                    unavailableContexts.Add("tax type for VAT code lists");
                return false;
            }
            void AddExemptions(IEnumerable<XElement> taxes, XName name)
            {
                foreach (var tax in taxes)
                {
                    if (!FrenchInvoice15VatExemptionMapping.TryCode(tax, name, out var code))
                    {
                        unavailableContexts.Add("unambiguous VAT exemption code");
                        Add("vatExemption", tax.Elements(name).Where(field => !field.HasElements));
                    }
                    else if (code is not null) items.Add(("vatExemption", code, code.Value));
                }
            }
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                var document = root.Element(Cii + "ExchangedDocument");
                var transaction = root.Element(Cii + "SupplyChainTradeTransaction");
                var settlement = transaction?.Element(Ram + "ApplicableHeaderTradeSettlement");
                Add("invoiceType", (settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).SelectMany(d => d.Elements(Ram + "TypeCode")));
                AddAttributes("dateFormat", root.Descendants(Udt + "DateTimeString").Attributes("format"));
                AddAttributes("dateFormat", root.Descendants(Qdt + "DateTimeString").Attributes("format"));
                Add("invoiceType", document?.Elements(Ram + "TypeCode") ?? []);
                Add("language", document?.Elements(Ram + "LanguageID") ?? []);
                Add("noteSubject", (document?.Elements(Ram + "IncludedNote") ?? []).SelectMany(n => n.Elements(Ram + "SubjectCode")));
                Add("currency", (settlement?.Elements(Ram + "InvoiceCurrencyCode") ?? []).Concat(settlement?.Elements(Ram + "TaxCurrencyCode") ?? []));
                Add("paymentMeans", (settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans") ?? []).SelectMany(p => p.Elements(Ram + "TypeCode")));
                var agreement = transaction?.Element(Ram + "ApplicableHeaderTradeAgreement");
                Add("referenceType", (agreement?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                    .Where(d => (string?)d.Element(Ram + "TypeCode") == "130").SelectMany(d => d.Elements(Ram + "ReferenceTypeCode")));
                var parties = (agreement?.Elements() ?? []).Where(p => p.Name == Ram + "SellerTradeParty" || p.Name == Ram + "BuyerTradeParty" ||
                    p.Name == Ram + "SellerTaxRepresentativeTradeParty" || p.Name == Ram + "BuyerAgentTradeParty" || p.Name == Ram + "SalesAgentTradeParty")
                    .Concat((settlement?.Elements() ?? []).Where(p => p.Name == Ram + "PayeeTradeParty" || p.Name == Ram + "PayerTradeParty" ||
                        p.Name == Ram + "InvoiceeTradeParty" || p.Name == Ram + "InvoicerTradeParty"));
                var endpointParties = (agreement?.Elements() ?? []).Where(p => p.Name == Ram + "SellerTradeParty" || p.Name == Ram + "BuyerTradeParty" || p.Name == Ram + "SellerTaxRepresentativeTradeParty")
                    .Concat(settlement?.Elements(Ram + "PayeeTradeParty") ?? []);
                var extensionEndpointParties = (agreement?.Elements() ?? []).Where(p => p.Name == Ram + "BuyerAgentTradeParty" || p.Name == Ram + "SalesAgentTradeParty")
                    .Concat((settlement?.Elements() ?? []).Where(p => p.Name == Ram + "PayerTradeParty" || p.Name == Ram + "InvoiceeTradeParty" || p.Name == Ram + "InvoicerTradeParty"));
                AddAttributes("partyIdentifierScheme", parties.SelectMany(p => p.Elements(Ram + "GlobalID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", parties.SelectMany(p => p.Elements(Ram + "SpecifiedLegalOrganization")).SelectMany(o => o.Elements(Ram + "ID")).Attributes("schemeID"));
                AddAttributes("endpointScheme", endpointParties.SelectMany(p => p.Elements(Ram + "URIUniversalCommunication")).SelectMany(u => u.Elements(Ram + "URIID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", extensionEndpointParties.SelectMany(p => p.Elements(Ram + "URIUniversalCommunication")).SelectMany(u => u.Elements(Ram + "URIID")).Attributes("schemeID"));
                Add("country", parties.SelectMany(p => p.Elements(Ram + "PostalTradeAddress")).SelectMany(a => a.Elements(Ram + "CountryID")));
                var lines = transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [];
                var lineSellers = lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement")).SelectMany(a => a.Elements(Ram + "ItemSellerTradeParty"));
                AddAttributes("partyIdentifierScheme", lineSellers.SelectMany(p => p.Elements(Ram + "GlobalID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", lineSellers.SelectMany(p => p.Elements(Ram + "SpecifiedLegalOrganization")).SelectMany(o => o.Elements(Ram + "ID")).Attributes("schemeID"));
                AddAttributes("endpointScheme", lineSellers.SelectMany(p => p.Elements(Ram + "URIUniversalCommunication")).SelectMany(u => u.Elements(Ram + "URIID")).Attributes("schemeID"));
                Add("country", lineSellers.SelectMany(p => p.Elements(Ram + "PostalTradeAddress")).SelectMany(a => a.Elements(Ram + "CountryID")));
                Add("country", (transaction?.Elements(Ram + "ApplicableHeaderTradeDelivery") ?? []).SelectMany(d => d.Elements(Ram + "ShipToTradeParty"))
                    .SelectMany(p => p.Elements(Ram + "PostalTradeAddress")).SelectMany(a => a.Elements(Ram + "CountryID")));
                AddAttributes("partyIdentifierScheme", (transaction?.Elements(Ram + "ApplicableHeaderTradeDelivery") ?? []).SelectMany(d => d.Elements(Ram + "ShipToTradeParty"))
                    .SelectMany(p => p.Elements(Ram + "GlobalID")).Attributes("schemeID"));
                Add("country", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeDelivery")).SelectMany(d => d.Elements(Ram + "ShipToTradeParty"))
                    .SelectMany(p => p.Elements(Ram + "PostalTradeAddress")).SelectMany(a => a.Elements(Ram + "CountryID")));
                AddAttributes("partyIdentifierScheme", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeDelivery")).SelectMany(d => d.Elements(Ram + "ShipToTradeParty"))
                    .SelectMany(p => p.Elements(Ram + "GlobalID")).Attributes("schemeID"));
                Add("country", lines.SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct"))
                    .SelectMany(p => p.Elements(Ram + "OriginTradeCountry")).SelectMany(c => c.Elements(Ram + "ID")));
                Add("lineReason", lines.SelectMany(l => l.Elements(Ram + "AssociatedDocumentLineDocument")).SelectMany(d => d.Elements(Ram + "LineStatusReasonCode")));
                Add("lineStatus", lines.SelectMany(l => l.Elements(Ram + "AssociatedDocumentLineDocument")).SelectMany(d => d.Elements(Ram + "LineStatusCode")));
                Add("transportMode", (transaction?.Elements(Ram + "ApplicableHeaderTradeDelivery") ?? [])
                    .SelectMany(d => d.Elements(Ram + "RelatedSupplyChainConsignment")).SelectMany(c => c.Elements(Ram + "SpecifiedLogisticsTransportMovement"))
                    .SelectMany(m => m.Elements(Ram + "ModeCode")));
                Add("priceSpecification", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement"))
                    .SelectMany(a => a.Elements().Where(e => e.Name == Ram + "GrossPriceProductTradePrice" || e.Name == Ram + "NetPriceProductTradePrice"))
                    .SelectMany(p => p.Elements(Ram + "TypeCode")));
                Add("characteristic", lines.SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct"))
                    .SelectMany(p => p.Elements(Ram + "ApplicableProductCharacteristic")).SelectMany(p => p.Elements(Ram + "TypeCode"))
                    .Where(code => (string?)code.Attribute("listID") == "6313"));
                var lineSettlements = lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement"));
                Add("invoiceType", lineSettlements.SelectMany(s => s.Elements(Ram + "InvoiceReferencedDocument")).SelectMany(d => d.Elements(Ram + "TypeCode")));
                Add("taxDueDateTypeCii", lineSettlements.SelectMany(s => s.Elements(Ram + "ApplicableTradeTax"))
                    .Where(t => IsVat(t.Elements(Ram + "TypeCode"), t.Elements(Ram + "DueDateTypeCode").Any())).SelectMany(t => t.Elements(Ram + "DueDateTypeCode")));
                Add("referenceType", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement"))
                    .SelectMany(s => s.Elements(Ram + "AdditionalReferencedDocument"))
                    .Where(d => (string?)d.Element(Ram + "TypeCode") == "130").SelectMany(d => d.Elements(Ram + "ReferenceTypeCode")));
                AddAttributes("itemIdentifierScheme", lines.SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct"))
                    .SelectMany(p => p.Elements(Ram + "DesignatedProductClassification")).SelectMany(c => c.Elements(Ram + "ClassCode")).Attributes("listID"));
                // BT-157-1 uses ISO 6523 (the same trusted ICD list as party
                // identifiers), whereas BT-158-1 uses UNTDID 7143 above.
                AddAttributes("partyIdentifierScheme", lines.SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct"))
                    .SelectMany(p => p.Elements(Ram + "GlobalID")).Attributes("schemeID"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeDelivery")).SelectMany(d => d.Elements(Ram + "BilledQuantity")).Attributes("unitCode"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement"))
                    .SelectMany(a => a.Elements(Ram + "NetPriceProductTradePrice")).SelectMany(p => p.Elements(Ram + "BasisQuantity")).Attributes("unitCode"));
                if (extendedInvoice)
                    AddAttributes("unit", lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement"))
                        .SelectMany(a => a.Elements(Ram + "GrossPriceProductTradePrice")).SelectMany(p => p.Elements(Ram + "BasisQuantity")).Attributes("unitCode"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements(Ram + "SpecifiedTradeProduct"))
                    .SelectMany(p => p.Elements(Ram + "ApplicableProductCharacteristic")).SelectMany(p => p.Elements(Ram + "ValueMeasure")).Attributes("unitCode"));
                AddAttributes("attachmentMime", (agreement?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                    .SelectMany(d => d.Elements(Ram + "AttachmentBinaryObject")).Attributes("mimeCode"));
                var allowances = (settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? [])
                    .Concat(lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement")).SelectMany(s => s.Elements(Ram + "SpecifiedTradeAllowanceCharge")));
                foreach (var allowance in allowances)
                {
                    var containers = allowance.Elements(Ram + "ChargeIndicator").Take(2).ToArray();
                    var flags = containers.Length == 1 ? containers[0].Elements(Udt + "Indicator").Take(2).ToArray() : [];
                    var indicator = flags.Length == 1 && !flags[0].HasElements ? flags[0].Value.Trim() : null;
                    if (indicator is "true" or "1") Add("chargeReason", allowance.Elements(Ram + "ReasonCode"));
                    else if (indicator is "false" or "0") Add("allowanceReason", allowance.Elements(Ram + "ReasonCode"));
                    else if (allowance.Elements(Ram + "ReasonCode").Any()) unavailableContexts.Add("adjustment indicator for reason code");
                }
                if (extendedInvoice)
                {
                    var priceAdjustments = lines.SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeAgreement"))
                        .SelectMany(a => a.Elements(Ram + "GrossPriceProductTradePrice"))
                        .SelectMany(p => p.Elements(Ram + "AppliedTradeAllowanceCharge"));
                    foreach (var adjustment in priceAdjustments)
                    {
                        var containers = adjustment.Elements(Ram + "ChargeIndicator").Take(2).ToArray();
                        var flags = containers.Length == 1 ? containers[0].Elements(Udt + "Indicator").Take(2).ToArray() : [];
                        var indicator = flags.Length == 1 && !flags[0].HasElements ? flags[0].Value.Trim() : null;
                        if (indicator is "true" or "1") Add("chargeReason", adjustment.Elements(Ram + "ReasonCode"));
                        else if (indicator is "false" or "0") Add("allowanceReason", adjustment.Elements(Ram + "ReasonCode"));
                        else if (adjustment.Elements(Ram + "ReasonCode").Any()) unavailableContexts.Add("price adjustment indicator for reason code");
                    }
                }
                var allTaxes = (settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Concat((settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).SelectMany(a => a.Elements(Ram + "CategoryTradeTax")))
                    .Concat((transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).SelectMany(l => l.Elements(Ram + "SpecifiedLineTradeSettlement")).SelectMany(s => s.Elements(Ram + "ApplicableTradeTax")));
                var taxes = allTaxes.Where(t => IsMappedVat(t, true));
                Add("vatCategory", taxes.SelectMany(t => t.Elements(Ram + "CategoryCode")));
                AddExemptions(taxes, Ram + "ExemptionReasonCode");
                Add("taxDueDateTypeCii", (settlement?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Where(t => IsVat(t.Elements(Ram + "TypeCode"), t.Elements(Ram + "DueDateTypeCode").Any())).SelectMany(t => t.Elements(Ram + "DueDateTypeCode")));
                Add("taxType", allTaxes.SelectMany(t => t.Elements(Ram + "TypeCode")));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                Add("invoiceType", root.Elements(Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")));
                Add("invoiceType", root.Elements(Cac + "BillingReference").SelectMany(r => r.Elements(Cac + "InvoiceDocumentReference")).SelectMany(d => d.Elements(Cbc + "DocumentTypeCode")));
                Add("currency", root.Elements(Cbc + "DocumentCurrencyCode").Concat(root.Elements(Cbc + "TaxCurrencyCode")));
                Add("paymentMeans", root.Elements(Cac + "PaymentMeans").SelectMany(p => p.Elements(Cbc + "PaymentMeansCode")));
                Add("taxDueDateTypeUbl", root.Elements(Cac + "InvoicePeriod").SelectMany(p => p.Elements(Cbc + "DescriptionCode")));
                AddAttributes("referenceType", root.Elements(Cac + "AdditionalDocumentReference").Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130")
                    .SelectMany(d => d.Elements(Cbc + "ID")).Attributes("schemeID"));
                foreach (var note in root.Elements(Cbc + "Note"))
                    if (note.Value.Length >= 5 && note.Value[0] == '#' && note.Value[4] == '#' &&
                        note.Value.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
                        items.Add(("noteSubject", note, note.Value.Substring(1, 3)));
                var invoiceParties = root.Elements().Where(e => e.Name == Cac + "AccountingSupplierParty" || e.Name == Cac + "AccountingCustomerParty")
                    .SelectMany(p => p.Elements(Cac + "Party"));
                var endpointParties = invoiceParties.Concat(root.Elements(Cac + "TaxRepresentativeParty")).Concat(root.Elements(Cac + "PayeeParty"));
                var extensionEndpointParties = root.Elements(Cac + "PaymentMeans").Elements(Cac + "PaymentMandate").Elements(Cac + "PayerParty")
                    .Concat(invoiceParties.Elements(Cac + "AgentParty")).Concat(invoiceParties.Elements(Cac + "ServiceProviderParty").Elements(Cac + "Party"));
                var parties = endpointParties.Concat(extensionEndpointParties);
                AddAttributes("partyIdentifierScheme", parties.SelectMany(p => p.Elements(Cac + "PartyIdentification")).SelectMany(p => p.Elements(Cbc + "ID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", parties.SelectMany(p => p.Elements(Cac + "PartyLegalEntity")).SelectMany(o => o.Elements(Cbc + "CompanyID")).Attributes("schemeID"));
                AddAttributes("endpointScheme", endpointParties.SelectMany(p => p.Elements(Cbc + "EndpointID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", extensionEndpointParties.SelectMany(p => p.Elements(Cbc + "EndpointID")).Attributes("schemeID"));
                Add("country", parties.SelectMany(p => p.Elements(Cac + "PostalAddress")).SelectMany(a => a.Elements(Cac + "Country")).SelectMany(c => c.Elements(Cbc + "IdentificationCode")));
                var lines = root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine");
                var lineSellers = lines.SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "ManufacturerParty"));
                AddAttributes("partyIdentifierScheme", lineSellers.SelectMany(p => p.Elements(Cac + "PartyIdentification")).SelectMany(p => p.Elements(Cbc + "ID")).Attributes("schemeID"));
                AddAttributes("partyIdentifierScheme", lineSellers.SelectMany(p => p.Elements(Cac + "PartyLegalEntity")).SelectMany(p => p.Elements(Cbc + "CompanyID")).Attributes("schemeID"));
                AddAttributes("endpointScheme", lineSellers.SelectMany(p => p.Elements(Cbc + "EndpointID")).Attributes("schemeID"));
                Add("country", lineSellers.SelectMany(p => p.Elements(Cac + "PostalAddress")).SelectMany(a => a.Elements(Cac + "Country")).SelectMany(c => c.Elements(Cbc + "IdentificationCode")));
                Add("country", root.Elements(Cac + "Delivery").SelectMany(d => d.Elements(Cac + "DeliveryLocation"))
                    .SelectMany(l => l.Elements(Cac + "Address")).SelectMany(a => a.Elements(Cac + "Country")).SelectMany(c => c.Elements(Cbc + "IdentificationCode")));
                AddAttributes("partyIdentifierScheme", root.Elements(Cac + "Delivery").Elements(Cac + "DeliveryLocation").Elements(Cbc + "ID").Attributes("schemeID"));
                Add("country", lines.SelectMany(l => l.Elements(Cac + "Delivery")).SelectMany(d => d.Elements(Cac + "DeliveryLocation"))
                    .SelectMany(l => l.Elements(Cac + "Address")).SelectMany(a => a.Elements(Cac + "Country")).SelectMany(c => c.Elements(Cbc + "IdentificationCode")));
                AddAttributes("partyIdentifierScheme", lines.Elements(Cac + "Delivery").Elements(Cac + "DeliveryLocation").Elements(Cbc + "ID").Attributes("schemeID"));
                Add("country", lines.SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "OriginCountry"))
                    .SelectMany(c => c.Elements(Cbc + "IdentificationCode")));
                Add("characteristic", lines.SelectMany(l => l.Elements(Cac + "Item"))
                    .SelectMany(i => i.Elements(Cac + "AdditionalItemProperty")).SelectMany(p => p.Elements(Cbc + "NameCode"))
                    .Where(code => (string?)code.Attribute("listID") == "6313"));
                var lineReferences = lines.SelectMany(l => l.Elements(Cac + "BillingReference")).SelectMany(r => r.Elements(Cac + "InvoiceDocumentReference")).ToArray();
                Add("taxDueDateTypeUbl", lines.SelectMany(l => l.Elements(Cac + "InvoicePeriod")).SelectMany(p => p.Elements(Cbc + "DescriptionCode")));
                var documentId = (string?)root.Element(Cbc + "ID");
                bool HasGroupMetadata(XElement reference) => reference.Element(Cbc + "DocumentStatusCode") is not null ||
                    reference.Parent?.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is not null;
                if (string.IsNullOrWhiteSpace(documentId) && lineReferences.Any(HasGroupMetadata))
                    unavailableContexts.Add("invoice identifier for line status");
                Add("invoiceType", lineReferences.Where(reference => !(HasGroupMetadata(reference) &&
                        (string.IsNullOrWhiteSpace(documentId) || (string?)reference.Element(Cbc + "ID") == documentId)))
                    .SelectMany(d => d.Elements(Cbc + "DocumentTypeCode")));
                Add("lineReason", lineReferences.Where(r => !string.IsNullOrWhiteSpace(documentId) && (string?)r.Element(Cbc + "ID") == documentId)
                    .SelectMany(r => r.Elements(Cbc + "DocumentStatusCode")));
                AddAttributes("referenceType", lines.SelectMany(l => l.Elements(Cac + "DocumentReference"))
                    .Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130").SelectMany(d => d.Elements(Cbc + "ID")).Attributes("schemeID"));
                AddAttributes("itemIdentifierScheme", lines.SelectMany(l => l.Elements(Cac + "Item"))
                    .SelectMany(i => i.Elements(Cac + "CommodityClassification")).SelectMany(c => c.Elements(Cbc + "ItemClassificationCode")).Attributes("listID"));
                AddAttributes("partyIdentifierScheme", lines.SelectMany(l => l.Elements(Cac + "Item"))
                    .SelectMany(i => i.Elements(Cac + "StandardItemIdentification")).SelectMany(s => s.Elements(Cbc + "ID")).Attributes("schemeID"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements().Where(e => e.Name == Cbc + "InvoicedQuantity" || e.Name == Cbc + "CreditedQuantity")).Attributes("unitCode"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements(Cac + "Price")).SelectMany(p => p.Elements(Cbc + "BaseQuantity")).Attributes("unitCode"));
                AddAttributes("unit", lines.SelectMany(l => l.Elements(Cac + "Item"))
                    .SelectMany(i => i.Elements(Cac + "AdditionalItemProperty")).SelectMany(p => p.Elements(Cbc + "ValueQuantity")).Attributes("unitCode"));
                AddAttributes("attachmentMime", root.Elements(Cac + "AdditionalDocumentReference").SelectMany(d => d.Elements(Cac + "Attachment"))
                    .SelectMany(a => a.Elements(Cbc + "EmbeddedDocumentBinaryObject")).Attributes("mimeCode"));
                var allowances = root.Elements(Cac + "AllowanceCharge").Concat(lines.SelectMany(l => l.Elements(Cac + "AllowanceCharge")));
                foreach (var allowance in allowances)
                {
                    var flags = allowance.Elements(Cbc + "ChargeIndicator").Take(2).ToArray();
                    var indicator = flags.Length == 1 && !flags[0].HasElements ? flags[0].Value.Trim() : null;
                    if (indicator is "true" or "1") Add("chargeReason", allowance.Elements(Cbc + "AllowanceChargeReasonCode"));
                    else if (indicator is "false" or "0") Add("allowanceReason", allowance.Elements(Cbc + "AllowanceChargeReasonCode"));
                    else if (allowance.Elements(Cbc + "AllowanceChargeReasonCode").Any()) unavailableContexts.Add("adjustment indicator for reason code");
                }
                if (extendedInvoice)
                {
                    var priceAdjustments = lines.SelectMany(l => l.Elements(Cac + "Price")).SelectMany(p => p.Elements(Cac + "AllowanceCharge"));
                    foreach (var adjustment in priceAdjustments)
                    {
                        var flags = adjustment.Elements(Cbc + "ChargeIndicator").Take(2).ToArray();
                        var indicator = flags.Length == 1 && !flags[0].HasElements ? flags[0].Value.Trim() : null;
                        if (indicator is "true" or "1") Add("chargeReason", adjustment.Elements(Cbc + "AllowanceChargeReasonCode"));
                        else if (indicator is "false" or "0") Add("allowanceReason", adjustment.Elements(Cbc + "AllowanceChargeReasonCode"));
                        else if (adjustment.Elements(Cbc + "AllowanceChargeReasonCode").Any()) unavailableContexts.Add("price adjustment indicator for reason code");
                    }
                }
                var allTaxes = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal")).SelectMany(t => t.Elements(Cac + "TaxCategory"))
                    .Concat(root.Elements(Cac + "AllowanceCharge").SelectMany(a => a.Elements(Cac + "TaxCategory")))
                    .Concat(root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").SelectMany(l => l.Elements(Cac + "Item")).SelectMany(i => i.Elements(Cac + "ClassifiedTaxCategory")));
                var taxes = allTaxes.Where(t => IsMappedVat(t, false));
                Add("vatCategory", taxes.SelectMany(t => t.Elements(Cbc + "ID")));
                AddExemptions(taxes, Cbc + "TaxExemptionReasonCode");
                Add("taxType", allTaxes.SelectMany(t => t.Elements(Cac + "TaxScheme")).SelectMany(t => t.Elements(Cbc + "ID")));
            }
            else if (root.Name == Cdar + "CrossDomainAcknowledgementAndResponse")
            {
                if (FrenchCdarPublicStatuses.HasNonInvoiceObject(xml)) return Incomplete(lists);
                var boundEvents = FrenchCdar15ReasonContext.BindEvents(xml, root, reasonEvidence);
                var boundDetails = FrenchCdar15ReasonContext.BindDetails(xml, root, reasonEvidence);
                if (!FrenchCdar15ReasonContext.AllEvidenceBound(xml, root, reasonEvidence, boundEvents, boundDetails))
                    unavailableContexts.Add("unbound reason evidence");
                var references = root.Element(Cdar + "AcknowledgementDocument")?.Elements(Ram + "ReferenceReferencedDocument") ?? [];
                var cdarProfile = (string?)root.Element(Cdar + "ExchangedDocumentContext")?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID");
                if (cdarProfile is "urn.cpro.gouv.fr:1p0:CDV:invoice" or "urn.cpro.gouv.fr:1p0:CDV:einvoicingF2")
                    foreach (var reference in references)
                    {
                        var types = reference.Elements(Ram + "TypeCode").ToArray();
                        var statuses = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                        if (types.Length == 0) continue;
                        if (statuses.Length != 1 || statuses[0].HasElements || string.IsNullOrWhiteSpace(statuses[0].Value))
                            unavailableContexts.Add("referenced document status for invoice type");
                        else if (statuses[0].Value != "501") Add("invoiceType", types);
                    }
                AddAttributes("currency", references.SelectMany(r => r.Elements(Ram + "SpecifiedDocumentStatus"))
                    .SelectMany(s => s.Elements(Ram + "SpecifiedDocumentCharacteristic")).SelectMany(c => c.Elements(Ram + "ValueAmount")).Attributes("currencyID"));
                var exchangedDocuments = root.Elements(Cdar + "ExchangedDocument").Take(2).ToArray();
                var senders = exchangedDocuments.Length == 1 ? exchangedDocuments[0].Elements(Ram + "SenderTradeParty").Take(2).ToArray() : [];
                var senderIds = (senders.Length == 1 ? senders[0].Elements(Ram + "GlobalID") : Enumerable.Empty<XElement>())
                    .Where(id => (string?)id.Attribute("schemeID") == "0238").ToArray();
                var senderCodes = senderIds.Where(id => !id.HasElements && !string.IsNullOrWhiteSpace(id.Value))
                    .Select(id => id.Value).Distinct(StringComparer.Ordinal).Take(2).ToArray();
                var senderAmbiguous = exchangedDocuments.Length > 1 || senders.Length > 1 || senderIds.Any(id => id.HasElements) || senderCodes.Length > 1;
                var senderCode = senderAmbiguous ? null : senderCodes.SingleOrDefault();
                foreach (var reference in references)
                {
                    foreach (var detail in reference.Elements(Ram + "SpecifiedDocumentStatus"))
                    {
                        var detailStatus = detail.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                        var referenceStatus = reference.Elements(Ram + "ProcessConditionCode").Take(2).ToArray();
                        if (detailStatus.Length > 1 || detailStatus.Any(s => s.HasElements) ||
                            (detailStatus.Length == 0 && (referenceStatus.Length > 1 || referenceStatus.Any(s => s.HasElements))))
                        {
                            if (detail.Elements(Ram + "ReasonCode").Any()) unavailableContexts.Add("ambiguous status context");
                            continue;
                        }
                        var status = detailStatus.SingleOrDefault()?.Value ?? referenceStatus.SingleOrDefault()?.Value;
                        boundDetails.TryGetValue(detail, out var detailEvidence);
                        foreach (var reason in detail.Elements(Ram + "ReasonCode"))
                        {
                            if (reason.HasElements) { unavailableContexts.Add("ambiguous reason code"); continue; }
                            boundEvents.TryGetValue(reason, out var eventEvidence);
                            if (status is "200" or "206" or "207" or "208" or "221" or "501")
                            {
                                // These lists depend on status alone. Conflicts in
                                // unrelated event facts remain incomplete but do not
                                // suppress an independently decidable membership error.
                                var directCurrentConflict = eventEvidence?.IsCurrentStatus is not null && detailEvidence?.IsCurrentStatus is not null && eventEvidence.IsCurrentStatus != detailEvidence.IsCurrentStatus;
                                if (directCurrentConflict ||
                                    (eventEvidence?.SenderIsB2gPlatform is not null && detailEvidence?.SenderIsB2gPlatform is not null && eventEvidence.SenderIsB2gPlatform != detailEvidence.SenderIsB2gPlatform) ||
                                    (eventEvidence?.RejectedAtEmission is not null && detailEvidence?.RejectedAtEmission is not null && eventEvidence.RejectedAtEmission != detailEvidence.RejectedAtEmission))
                                    unavailableContexts.Add("conflicting event context");
                                var current = directCurrentConflict ? null : eventEvidence?.IsCurrentStatus ?? detailEvidence?.IsCurrentStatus;
                                if (detailStatus.Length == 0 && current is null && !directCurrentConflict) current = true;
                                if ((detailStatus.Length == 0 && current == false) ||
                                    (detailStatus.Length == 1 && current == true && (referenceStatus.Length != 1 || referenceStatus[0].HasElements || referenceStatus[0].Value != status)))
                                    unavailableContexts.Add("conflicting event context");
                                var eventSender = eventEvidence?.SenderIsB2gPlatform ?? detailEvidence?.SenderIsB2gPlatform;
                                var directEventDirection = eventEvidence?.RejectedAtEmission ?? detailEvidence?.RejectedAtEmission;
                                if (current == true && ((eventSender is not null && senderCode is not null && eventSender != (senderCode == "9999")) ||
                                    (directEventDirection is not null && rejectedAtEmission is not null && directEventDirection != rejectedAtEmission)))
                                    unavailableContexts.Add("conflicting event context");
                                var directList = "cdarReason" + status;
                                if (lists.HasList(directList)) items.Add((directList, reason, reason.Value));
                                else unavailableContexts.Add("status reason list or status context");
                                continue;
                            }
                            var currentConflict = eventEvidence?.IsCurrentStatus is not null && detailEvidence?.IsCurrentStatus is not null &&
                                eventEvidence.IsCurrentStatus != detailEvidence.IsCurrentStatus;
                            if (currentConflict) unavailableContexts.Add("conflicting event context");
                            var isCurrent = currentConflict ? null : eventEvidence?.IsCurrentStatus ?? detailEvidence?.IsCurrentStatus;
                            if (detailStatus.Length == 0)
                            {
                                if (isCurrent == false) { unavailableContexts.Add("conflicting event context"); currentConflict = true; }
                                isCurrent = currentConflict ? null : true;
                            }
                            else if (referenceStatus.Length == 1 && !referenceStatus[0].HasElements && !string.IsNullOrWhiteSpace(referenceStatus[0].Value))
                            {
                                if (referenceStatus[0].Value != status)
                                {
                                    if (isCurrent == true || currentConflict) { unavailableContexts.Add("conflicting event context"); isCurrent = null; }
                                    else isCurrent = false;
                                }
                            }
                            else if (isCurrent == true) { unavailableContexts.Add("ambiguous current status context"); isCurrent = null; }
                            if (status == "210" && isCurrent == true && senderAmbiguous) unavailableContexts.Add("ambiguous sender context");
                            var senderConflict = eventEvidence?.SenderIsB2gPlatform is not null && detailEvidence?.SenderIsB2gPlatform is not null &&
                                eventEvidence.SenderIsB2gPlatform != detailEvidence.SenderIsB2gPlatform;
                            if (senderConflict) unavailableContexts.Add("conflicting sender context");
                            var senderFact = senderConflict ? null : eventEvidence?.SenderIsB2gPlatform ?? detailEvidence?.SenderIsB2gPlatform;
                            var eventSenderCode = senderConflict ? null : isCurrent == true ? (senderAmbiguous ? null : senderCode) : senderFact switch { true => "9999", false => "other", null => null };
                            if (isCurrent == true && senderFact is not null && senderCode is not null && (senderCode == "9999") != senderFact.Value)
                            { unavailableContexts.Add("conflicting sender context"); eventSenderCode = null; }
                            var directionConflict = eventEvidence?.RejectedAtEmission is not null && detailEvidence?.RejectedAtEmission is not null &&
                                eventEvidence.RejectedAtEmission != detailEvidence.RejectedAtEmission;
                            if (directionConflict) unavailableContexts.Add("conflicting rejection direction");
                            var eventDirection = directionConflict ? null : eventEvidence?.RejectedAtEmission ?? detailEvidence?.RejectedAtEmission;
                            if (isCurrent == true && eventDirection is not null && rejectedAtEmission is not null && eventDirection != rejectedAtEmission)
                            { unavailableContexts.Add("conflicting rejection direction"); directionConflict = true; }
                            var rejectionDirection = directionConflict ? null : eventDirection ?? (isCurrent == true ? rejectedAtEmission : null);
                            var list = status switch
                            {
                                "200" or "206" or "207" or "208" or "221" or "501" => "cdarReason" + status,
                                "213" => rejectionDirection == true ? "cdarReason213Emission" : rejectionDirection == false ? "cdarReason213Reception" : "cdarReason213",
                                "210" => eventSenderCode == "9999" ? "cdarReason210B2G" : "cdarReason210B2B",
                                _ => null
                            };
                            if (status == "213" && rejectionDirection is null && !lists.HasList("cdarReason213") &&
                                lists.HasList("cdarReason213Emission") && lists.HasList("cdarReason213Reception"))
                            {
                                if (lists.Contains("cdarReason213Emission", reason.Value) == lists.Contains("cdarReason213Reception", reason.Value))
                                    list = "cdarReason213Emission";
                                else { unavailableContexts.Add("rejection direction"); continue; }
                            }
                            if (list is null)
                            {
                                if (status is not null && FrenchCdar15Supplement.IsKnownInvoiceStatus(status) && lists.HasList("cdarReasonStatuses") &&
                                    !lists.Contains("cdarReasonStatuses", status))
                                    items.Add(("cdarReasonStatuses", reason, status));
                                else unavailableContexts.Add("status reason list or status context");
                                continue;
                            }
                            if (!lists.HasList(list)) { unavailableContexts.Add("status reason list or status context"); continue; }
                            if (status == "213" && rejectionDirection is null && list == "cdarReason213" && lists.Contains(list, reason.Value))
                            {
                                if (!lists.HasList("cdarReason213Emission") || !lists.HasList("cdarReason213Reception") ||
                                    lists.Contains("cdarReason213Emission", reason.Value) != lists.Contains("cdarReason213Reception", reason.Value))
                                { unavailableContexts.Add("rejection direction"); continue; }
                            }
                            if (status == "210" && eventSenderCode is null)
                            {
                                // With no sender evidence, a reason is decidable only
                                // when both possible refusal lists agree.
                                if (!lists.HasList("cdarReason210B2G") ||
                                    lists.Contains("cdarReason210B2B", reason.Value) != lists.Contains("cdarReason210B2G", reason.Value))
                                { unavailableContexts.Add("B2G sender context"); continue; }
                            }
                            items.Add((list, reason, reason.Value));
                        }
                    }
                }
            }
            else return Incomplete(lists);
            var issues = new List<Issue>();
            var missingLists = new HashSet<string>(StringComparer.Ordinal);
            var complete = unavailableContexts.Count == 0;
            foreach (var context in unavailableContexts)
                issues.Add(new Issue("france-codelist-1.5", "information", "A code-list field could not be assessed without additional context: " + context + "."));
            void Missing(string name)
            {
                complete = false;
                if (!missingLists.Add(name)) return;
                if (issues.Count < 1000)
                    issues.Add(new Issue("france-codelist-1.5", "information", "A required trusted code list was not supplied: " + name));
            }
            foreach (var (name, node, value) in items)
            {
                var listId = (node as XElement)?.Attribute("listID")?.Value;
                if (extendedInvoice && name == "chargeReason" && listId == "5153")
                {
                    if (value == "VAT")
                    {
                        if (issues.Count >= 1000) return new(false, lists.DescriptorSha256, issues.AsReadOnly());
                        var vatPosition = (IXmlLineInfo)node;
                        issues.Add(new Issue("france-codelist-1.5", "error", "VAT cannot be used as a non-VAT tax code.", "AFNOR-1.5-CODE-nonVatTaxType")
                        {
                            Line = vatPosition.HasLineInfo() ? vatPosition.LineNumber : null,
                            Column = vatPosition.HasLineInfo() ? vatPosition.LinePosition : null
                        });
                        continue;
                    }
                    if (!lists.HasList("nonVatTaxType")) { Missing("nonVatTaxType"); continue; }
                    if (lists.Contains("nonVatTaxType", value)) continue;
                    if (issues.Count >= 1000) return new(false, lists.DescriptorSha256, issues.AsReadOnly());
                    var position = (IXmlLineInfo)node;
                    issues.Add(new Issue("france-codelist-1.5", "error", "The non-VAT tax code is absent from the trusted list.", "AFNOR-1.5-CODE-nonVatTaxType")
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                    continue;
                }
                if (!lists.HasList(name)) { Missing(name); continue; }
                if (lists.Contains(name, value)) continue;
                // Both extended profiles permit a non-VAT tax code in the same
                // charge field as the ordinary charge reason.
                if (name == "chargeReason" && extendedInvoice)
                {
                    if (!lists.HasList("nonVatTaxType")) { Missing("nonVatTaxType"); continue; }
                    if (lists.Contains("nonVatTaxType", value))
                    {
                        if (issues.Count >= 1000) return new(false, lists.DescriptorSha256, issues.AsReadOnly());
                        var position = (IXmlLineInfo)node;
                        issues.Add(new Issue("france-codelist-1.5", "error", "A non-VAT tax code requires list identifier 5153.", "AFNOR-1.5-CODE-nonVatTaxList")
                        {
                            Line = position.HasLineInfo() ? position.LineNumber : null,
                            Column = position.HasLineInfo() ? position.LinePosition : null
                        });
                        continue;
                    }
                }
                if (issues.Count >= 1000) return new(false, lists.DescriptorSha256, issues.AsReadOnly());
                var line = (IXmlLineInfo)node;
                issues.Add(new Issue("france-codelist-1.5", "error", "The value is absent from the trusted " + name + " list.", "AFNOR-1.5-CODE-" + name)
                {
                    Line = line.HasLineInfo() ? line.LineNumber : null,
                    Column = line.HasLineInfo() ? line.LinePosition : null
                });
            }
            return new(complete, lists.DescriptorSha256, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(lists); }
    }

    private static French15CodeListCheckResult Incomplete(French15CodeLists lists) =>
        new(false, lists.DescriptorSha256, [new Issue("france-codelist-1.5", "error", "The selected code-list checks could not be completed.")]);
}
