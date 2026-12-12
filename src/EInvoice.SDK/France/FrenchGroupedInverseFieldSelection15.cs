// Applies caller-authenticated, source-bound inverse-unit field decisions.
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Applicability of one captured inverse-unit field occurrence.</summary>
/// <param name="Scope">"header", "payment", "line", or in complete occurrence mode "header-delivery", "line-delivery", or "line-settlement".</param>
/// <param name="LineId">Source DETAIL line ID for line, line-delivery and line-settlement scopes; null otherwise.</param>
/// <param name="Field">The source XML element local name in its documented scope.</param>
/// <param name="Occurrence">Zero-based occurrence of that field within its source parent.</param>
/// <param name="Applies">Whether this exact source occurrence applies to the inverse unit.</param>
public sealed record FrenchGroupedInverseFieldFact15(string Scope, string? LineId, string Field, int Occurrence, bool Applies);

internal static class FrenchGroupedInverseFieldSelection15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<XName> CiiAgreementFields =
    [Ram + "BuyerReference", Ram + "BuyerRequisitionerTradeParty", Ram + "ApplicableTradeDeliveryTerms", Ram + "SellerOrderReferencedDocument",
     Ram + "BuyerOrderReferencedDocument", Ram + "QuotationReferencedDocument", Ram + "ContractReferencedDocument", Ram + "DemandForecastReferencedDocument",
     Ram + "PromotionalDealReferencedDocument", Ram + "AdditionalReferencedDocument", Ram + "UltimateCustomerOrderReferencedDocument"];
    private static readonly HashSet<XName> CiiAccountFields =
    [Ram + "PayableSpecifiedTradeAccountingAccount", Ram + "ReceivableSpecifiedTradeAccountingAccount", Ram + "PurchaseSpecifiedTradeAccountingAccount",
     Ram + "SalesSpecifiedTradeAccountingAccount", Ram + "SpecifiedTradeSettlementFinancialCard"];

    // Additional payment aggregates can be carried intact when a multi-seller unit owns the occurrence.
    internal static readonly IReadOnlySet<XName> GroupCiiPaymentFields = new HashSet<XName>
    {
        Ram + "CreditorReferenceTypeCode", Ram + "CreditorReferenceType", Ram + "CreditorReferenceIssuerID",
        Ram + "PaymentCurrencyCode", Ram + "InvoiceApplicableTradeCurrencyExchange", Ram + "PaymentApplicableTradeCurrencyExchange",
        Ram + "LetterOfCreditReferencedDocument", Ram + "FactoringAgreementReferencedDocument", Ram + "FactoringListReferencedDocument",
        Ram + "SpecifiedTradeSettlementFinancialCard", Ram + "SpecifiedAdvancePayment", Ram + "UltimatePayeeTradeParty"
    };

    internal static readonly HashSet<XName> HeaderAccounts =
    [Ram + "PayableSpecifiedTradeAccountingAccount", Ram + "ReceivableSpecifiedTradeAccountingAccount",
     Ram + "PurchaseSpecifiedTradeAccountingAccount", Ram + "SalesSpecifiedTradeAccountingAccount"];

    internal static readonly HashSet<XName> LinePaymentFields =
    [Ram + "PaymentReference", Ram + "InvoiceIssuerReference", Ram + "SpecifiedTradePaymentTerms"];

    internal static void RequireSupportedLine(XElement line, bool cii, bool groupOccurrences = false)
    {
        static void Known(XElement parent, HashSet<XName> supported)
        {
            if (parent.Elements().Any(element => !supported.Contains(element.Name)))
                throw new InvalidDataException("A selected grouped line has unsupported source fields.");
        }
        if (cii)
        {
            Known(line, [Ram + "AssociatedDocumentLineDocument", Ram + "SpecifiedTradeProduct", Ram + "SpecifiedLineTradeAgreement", Ram + "SpecifiedLineTradeDelivery", Ram + "SpecifiedLineTradeSettlement"]);
            var agreement = line.Elements(Ram + "SpecifiedLineTradeAgreement").Single();
            var agreementSupported = new HashSet<XName>(CiiAgreementFields) { Ram + "GrossPriceProductTradePrice", Ram + "NetPriceProductTradePrice", Ram + "ItemSellerTradeParty", Ram + "EffectiveNetProductTradePrice" };
            Known(agreement, agreementSupported);
            var settlement = line.Elements(Ram + "SpecifiedLineTradeSettlement").Single();
            var settlementSupported = new HashSet<XName>(CiiAccountFields) { Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge",
                Ram + "SpecifiedTradeSettlementLineMonetarySummation", Ram + "InvoiceReferencedDocument", Ram + "AdditionalReferencedDocument" };
            if (groupOccurrences) settlementSupported.UnionWith(LinePaymentFields);
            Known(settlement, settlementSupported);
        }
        else
        {
            var supported = new HashSet<XName> { Cbc + "ID", Cbc + "UUID", Cac + "PricingReference", Cac + "OriginatorParty", Cac + "PaymentTerms", Cac + "DeliveryTerms", Cac + "ItemPriceExtension", Cbc + "Note", Cbc + "InvoicedQuantity", Cbc + "CreditedQuantity", Cbc + "LineExtensionAmount",
                Cbc + "TaxPointDate", Cbc + "AccountingCostCode", Cbc + "AccountingCost", Cbc + "PaymentPurposeCode", Cbc + "FreeOfChargeIndicator", Cac + "InvoicePeriod",
                Cac + "OrderLineReference", Cac + "DespatchLineReference", Cac + "ReceiptLineReference", Cac + "BillingReference", Cac + "DocumentReference", Cac + "Delivery",
                Cac + "AllowanceCharge", Cac + "TaxTotal", Cac + "WithholdingTaxTotal", Cac + "Item", Cac + "Price" };
            if (line.Name == Cac + "CreditNoteLine") supported.Add(Cac + "DiscrepancyResponse");
            Known(line, supported);
        }
    }

    internal sealed record Selection(byte[] SharedSource, byte[] LineSource, IReadOnlyDictionary<string, bool> LineDecisions);

    internal static Selection Select(byte[] source, byte[] selection, bool cii, IReadOnlyList<FrenchGroupedInverseFieldFact15> supplied, XmlInputLimits limits, bool lineOnly = false, bool groupOccurrences = false)
    {
        var facts = new Dictionary<(string Scope, string? LineId, string Field, int Occurrence), bool>();
        foreach (var fact in supplied)
        {
            if (fact is null || (fact.Scope is not ("header" or "payment" or "line") && !(groupOccurrences && fact.Scope is ("line-delivery" or "header-delivery" or "line-settlement"))) || string.IsNullOrWhiteSpace(fact.Field) ||
                (lineOnly && fact.Scope != "line") || fact.Occurrence < 0 || (fact.Scope is "line" or "line-delivery" or "line-settlement" ? string.IsNullOrWhiteSpace(fact.LineId) : fact.LineId is not null) ||
                !facts.TryAdd((fact.Scope, fact.LineId, fact.Field, fact.Occurrence), fact.Applies))
                throw new InvalidDataException("An inverse field decision is invalid or duplicated.");
        }
        var seen = new HashSet<(string Scope, string? LineId, string Field, int Occurrence)>();
        var shared = FrenchBoundedXml.Load(source);
        var lines = FrenchBoundedXml.Load(selection);
        var lineDecisions = new Dictionary<string, bool>(StringComparer.Ordinal);
        void Filter(XElement parent, string scope, string? lineId, HashSet<XName> names, bool keepEmptyDelivery = false, Func<XElement, bool>? isGroupMarker = null)
        {
            var counts = new Dictionary<XName, int>();
            foreach (var element in parent.Elements().Where(element => names.Contains(element.Name)).ToArray())
            {
                if (keepEmptyDelivery && element.Name == Ram + "ApplicableHeaderTradeDelivery" && !element.HasElements &&
                    !element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)) continue;
                counts.TryGetValue(element.Name, out var index);
                counts[element.Name] = index + 1;
                // Marker positions still count in the source numbering. Their ownership was
                // established by group selection and callers cannot override it here.
                if (isGroupMarker?.Invoke(element) == true) continue;
                var key = (scope, lineId, element.Name.LocalName, index);
                if (!facts.TryGetValue(key, out var applies) || !seen.Add(key))
                    throw new InvalidDataException("A captured inverse field lacks a unique allocation decision.");
                if (applies) continue;
                if (keepEmptyDelivery && element.Name == Ram + "ApplicableHeaderTradeDelivery")
                {
                    element.RemoveNodes();
                    foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).ToArray()) attribute.Remove();
                }
                else element.Remove();
            }
        }
        void FilterDelivery(XElement delivery, string scope, string? lineId)
        {
            // The billed quantity is the DETAIL quantity used in the unit's line calculation.
            var fields = delivery.Elements().Select(element => element.Name)
                .Where(name => lineId is null || name != Ram + "BilledQuantity").ToHashSet();
            if (fields.Any(name => name.Namespace != Ram)) throw new InvalidDataException("A grouped delivery child has an unknown namespace.");
            Filter(delivery, scope, lineId, fields);
        }
        if (cii)
        {
            var document = shared.Elements(Cii + "ExchangedDocument").Single();
            var transaction = shared.Elements(Cii + "SupplyChainTradeTransaction").Single();
            var agreement = transaction.Elements(Ram + "ApplicableHeaderTradeAgreement").Single();
            var settlement = transaction.Elements(Ram + "ApplicableHeaderTradeSettlement").Single();
            if (!lineOnly)
            {
                Filter(document, "header", null, [Ram + "IncludedNote", Ram + "CopyIndicator"]);
                Filter(agreement, "header", null, [Ram + "BuyerReference", Ram + "SellerOrderReferencedDocument", Ram + "BuyerOrderReferencedDocument", Ram + "ContractReferencedDocument", Ram + "AdditionalReferencedDocument", Ram + "SpecifiedProcuringProject", Ram + "SalesAgentTradeParty", Ram + "BuyerTaxRepresentativeTradeParty", Ram + "ProductEndUserTradeParty", Ram + "ApplicableTradeDeliveryTerms", Ram + "QuotationReferencedDocument", Ram + "BuyerAgentTradeParty", Ram + "UltimateCustomerOrderReferencedDocument"]);
                // Keep the mandatory CII wrapper. A caller can allocate it intact or
                // allocate each child independently, e.g. a destination and a despatch reference.
                if (groupOccurrences && supplied.Any(fact => fact.Scope == "header-delivery"))
                {
                    var headerDelivery = transaction.Elements(Ram + "ApplicableHeaderTradeDelivery").SingleOrDefault()
                        ?? throw new InvalidDataException("A header delivery allocation has no source delivery.");
                    FilterDelivery(headerDelivery, "header-delivery", null);
                }
                else Filter(transaction, "header", null, [Ram + "ApplicableHeaderTradeDelivery"], keepEmptyDelivery: true);
                if (groupOccurrences)
                {
                    Filter(settlement, "payment", null, GroupCiiPaymentFields.ToHashSet());
                    Filter(settlement, "header", null, HeaderAccounts);
                }
                Filter(settlement, "payment", null, [Ram + "CreditorReferenceID", Ram + "PaymentReference", Ram + "PayeeTradeParty", Ram + "SpecifiedTradeSettlementPaymentMeans", Ram + "SpecifiedTradePaymentTerms", Ram + "InvoiceIssuerReference", Ram + "InvoicerTradeParty", Ram + "InvoiceeTradeParty", Ram + "PayerTradeParty", Ram + "TaxApplicableTradeCurrencyExchange", Ram + "BillingSpecifiedPeriod"]);
            }
            foreach (var line in lines.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem"))
            {
                var ids = line.Elements(Ram + "AssociatedDocumentLineDocument").Elements(Ram + "LineID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !lineDecisions.TryAdd(ids[0].Value, true))
                    throw new InvalidDataException("A selected inverse line is ambiguous.");
                RequireSupportedLine(line, true, groupOccurrences);
                if (groupOccurrences)
                    Filter(line.Elements(Ram + "AssociatedDocumentLineDocument").Single(), "line", ids[0].Value, [Ram + "IncludedNote"]);
                var lineAgreement = line.Elements(Ram + "SpecifiedLineTradeAgreement").Single();
                Filter(lineAgreement, "line", ids[0].Value, CiiAgreementFields);
                var lineDelivery = line.Elements(Ram + "SpecifiedLineTradeDelivery").SingleOrDefault();
                if (lineDelivery is not null && groupOccurrences)
                {
                    FilterDelivery(lineDelivery, "line-delivery", ids[0].Value);
                }
                else if (lineDelivery is not null)
                    Filter(lineDelivery, "line", ids[0].Value, [Ram + "ShipToTradeParty", Ram + "UltimateShipToTradeParty", Ram + "DespatchAdviceReferencedDocument", Ram + "ReceivingAdviceReferencedDocument", Ram + "DeliveryNoteReferencedDocument"]);
                var lineSettlement = line.Elements(Ram + "SpecifiedLineTradeSettlement").Single();
                Filter(lineSettlement, "line", ids[0].Value, CiiAccountFields);
                if (groupOccurrences)
                {
                    Filter(lineSettlement, "line", ids[0].Value, [Ram + "BillingSpecifiedPeriod", Ram + "InvoiceReferencedDocument"]);
                    Filter(lineSettlement, "line-settlement", ids[0].Value, LinePaymentFields);
                    // Agreement and settlement can both own AdditionalReferencedDocument.
                    Filter(lineSettlement, "line-settlement", ids[0].Value, [Ram + "AdditionalReferencedDocument"],
                        isGroupMarker: element => (string?)element.Element(Ram + "TypeCode") == "130" &&
                            (string?)element.Element(Ram + "ReferenceTypeCode") is "AVV" or "AFL");
                }
            }
        }
        else
        {
            if (!lineOnly)
            {
                Filter(shared, "header", null, [Cbc + "Note", Cbc + "AccountingCost", Cbc + "BuyerReference", Cbc + "CopyIndicator", Cac + "InvoicePeriod", Cbc + "ProfileExecutionID", Cac + "StatementDocumentReference", Cac + "BuyerCustomerParty", Cac + "SellerSupplierParty", Cac + "DeliveryTerms", Cbc + "PricingCurrencyCode", Cbc + "PaymentCurrencyCode", Cbc + "PaymentAlternativeCurrencyCode", Cbc + "AccountingCostCode", Cac + "TaxExchangeRate", Cac + "PricingExchangeRate", Cac + "PaymentExchangeRate", Cac + "PaymentAlternativeExchangeRate", Cac + "Delivery", Cac + "OrderReference", Cac + "DespatchDocumentReference", Cac + "ReceiptDocumentReference", Cac + "OriginatorDocumentReference", Cac + "ContractDocumentReference", Cac + "AdditionalDocumentReference", Cac + "ProjectReference"]);
                if (groupOccurrences)
                    Filter(shared, "payment", null, [Cac + "PrepaidPayment"]);
                Filter(shared, "payment", null, [Cbc + "DueDate", Cac + "PayeeParty", Cac + "PaymentMeans", Cac + "PaymentTerms"]);
            }
            var lineName = lines.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
            var sourceId = (string?)shared.Element(Cbc + "ID");
            foreach (var line in lines.Elements(lineName))
            {
                var ids = line.Elements(Cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !lineDecisions.TryAdd(ids[0].Value, true))
                    throw new InvalidDataException("A selected inverse line is ambiguous.");
                RequireSupportedLine(line, false);
                var names = new HashSet<XName> { Cbc + "UUID", Cac + "PricingReference", Cac + "OriginatorParty", Cac + "PaymentTerms", Cac + "DeliveryTerms", Cac + "ItemPriceExtension", Cac + "Delivery", Cbc + "AccountingCostCode", Cbc + "AccountingCost", Cbc + "PaymentPurposeCode", Cac + "OrderLineReference", Cac + "DespatchLineReference", Cac + "ReceiptLineReference" };
                if (groupOccurrences) names.UnionWith([Cbc + "Note", Cbc + "TaxPointDate", Cbc + "FreeOfChargeIndicator", Cac + "InvoicePeriod"]);
                if (groupOccurrences)
                {
                    Filter(line, "line", ids[0].Value, [Cac + "DocumentReference"], isGroupMarker: element =>
                        (string?)element.Element(Cbc + "DocumentTypeCode") == "130" &&
                        (string?)element.Element(Cbc + "ID")?.Attribute("schemeID") is "AVV" or "AFL");
                    Filter(line, "line", ids[0].Value, [Cac + "BillingReference"], isGroupMarker: element =>
                        (string?)element.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == sourceId &&
                        (element.Elements(Cac + "BillingReferenceLine").Any() ||
                         element.Elements(Cac + "InvoiceDocumentReference").Elements(Cbc + "DocumentStatusCode").Any()));
                }
                if (lineName == Cac + "CreditNoteLine") names.Add(Cac + "DiscrepancyResponse");
                Filter(line, "line", ids[0].Value, names);
            }
        }
        if (seen.Count != facts.Count) throw new InvalidDataException("An inverse field decision does not match the captured source and selected lines.");
        return new(FrenchReporting15DocumentBuilder.SerializeBounded(shared, limits), FrenchReporting15DocumentBuilder.SerializeBounded(lines, limits), lineDecisions);
    }
}
