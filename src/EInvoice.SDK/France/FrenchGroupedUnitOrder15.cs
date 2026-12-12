using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchGroupedUnitOrder15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    // Direct children emitted by the mapper, in UBL 2.1 or CII sequence order.
    private static readonly Dictionary<XName, int> Invoice = Ranks(
        Cbc + "UBLVersionID", Cbc + "CustomizationID", Cbc + "ProfileID", Cbc + "ProfileExecutionID", Cbc + "ID",
        Cbc + "CopyIndicator", Cbc + "UUID", Cbc + "IssueDate", Cbc + "IssueTime", Cbc + "DueDate",
        Cbc + "InvoiceTypeCode", Cbc + "Note", Cbc + "TaxPointDate", Cbc + "DocumentCurrencyCode",
        Cbc + "TaxCurrencyCode", Cbc + "PricingCurrencyCode", Cbc + "PaymentCurrencyCode",
        Cbc + "PaymentAlternativeCurrencyCode", Cbc + "AccountingCostCode", Cbc + "AccountingCost",
        Cbc + "LineCountNumeric", Cbc + "BuyerReference", Cac + "InvoicePeriod", Cac + "OrderReference",
        Cac + "BillingReference", Cac + "DespatchDocumentReference", Cac + "ReceiptDocumentReference",
        Cac + "StatementDocumentReference", Cac + "OriginatorDocumentReference", Cac + "ContractDocumentReference",
        Cac + "AdditionalDocumentReference", Cac + "ProjectReference", Cac + "Signature",
        Cac + "AccountingSupplierParty", Cac + "AccountingCustomerParty", Cac + "PayeeParty",
        Cac + "BuyerCustomerParty", Cac + "SellerSupplierParty", Cac + "TaxRepresentativeParty", Cac + "Delivery",
        Cac + "DeliveryTerms", Cac + "PaymentMeans", Cac + "PaymentTerms", Cac + "PrepaidPayment",
        Cac + "AllowanceCharge", Cac + "TaxExchangeRate", Cac + "PricingExchangeRate", Cac + "PaymentExchangeRate",
        Cac + "PaymentAlternativeExchangeRate", Cac + "TaxTotal", Cac + "WithholdingTaxTotal",
        Cac + "LegalMonetaryTotal", Cac + "InvoiceLine");

    private static readonly Dictionary<XName, int> CreditNote = Ranks(
        Cbc + "UBLVersionID", Cbc + "CustomizationID", Cbc + "ProfileID", Cbc + "ProfileExecutionID", Cbc + "ID",
        Cbc + "CopyIndicator", Cbc + "UUID", Cbc + "IssueDate", Cbc + "IssueTime", Cbc + "TaxPointDate",
        Cbc + "CreditNoteTypeCode", Cbc + "Note", Cbc + "DocumentCurrencyCode", Cbc + "TaxCurrencyCode",
        Cbc + "PricingCurrencyCode", Cbc + "PaymentCurrencyCode", Cbc + "PaymentAlternativeCurrencyCode",
        Cbc + "AccountingCostCode", Cbc + "AccountingCost", Cbc + "LineCountNumeric", Cbc + "BuyerReference",
        Cac + "InvoicePeriod", Cac + "DiscrepancyResponse", Cac + "OrderReference", Cac + "BillingReference",
        Cac + "DespatchDocumentReference", Cac + "ReceiptDocumentReference", Cac + "ContractDocumentReference",
        Cac + "AdditionalDocumentReference", Cac + "StatementDocumentReference", Cac + "OriginatorDocumentReference",
        Cac + "Signature", Cac + "AccountingSupplierParty", Cac + "AccountingCustomerParty", Cac + "PayeeParty",
        Cac + "BuyerCustomerParty", Cac + "SellerSupplierParty", Cac + "TaxRepresentativeParty", Cac + "Delivery",
        Cac + "DeliveryTerms", Cac + "PaymentMeans", Cac + "PaymentTerms", Cac + "TaxExchangeRate",
        Cac + "PricingExchangeRate", Cac + "PaymentExchangeRate", Cac + "PaymentAlternativeExchangeRate",
        Cac + "AllowanceCharge", Cac + "TaxTotal", Cac + "LegalMonetaryTotal", Cac + "CreditNoteLine");

    private static readonly Dictionary<XName, int> CreditNoteLine = Ranks(
        Cbc + "ID", Cbc + "UUID", Cbc + "Note", Cbc + "CreditedQuantity", Cbc + "LineExtensionAmount",
        Cbc + "TaxPointDate", Cbc + "AccountingCostCode", Cbc + "AccountingCost", Cbc + "PaymentPurposeCode",
        Cbc + "FreeOfChargeIndicator", Cac + "InvoicePeriod", Cac + "OrderLineReference", Cac + "DiscrepancyResponse",
        Cac + "DespatchLineReference", Cac + "ReceiptLineReference", Cac + "BillingReference",
        Cac + "DocumentReference", Cac + "PricingReference", Cac + "OriginatorParty", Cac + "Delivery",
        Cac + "PaymentTerms", Cac + "TaxTotal", Cac + "AllowanceCharge", Cac + "Item", Cac + "Price",
        Cac + "DeliveryTerms", Cac + "SubCreditNoteLine", Cac + "ItemPriceExtension");

    private static readonly Dictionary<XName, int> InvoiceLine = Ranks(
        Cbc + "ID", Cbc + "UUID", Cbc + "Note", Cbc + "InvoicedQuantity", Cbc + "LineExtensionAmount",
        Cbc + "TaxPointDate", Cbc + "AccountingCostCode", Cbc + "AccountingCost", Cbc + "PaymentPurposeCode",
        Cbc + "FreeOfChargeIndicator", Cac + "InvoicePeriod", Cac + "OrderLineReference",
        Cac + "DespatchLineReference", Cac + "ReceiptLineReference", Cac + "BillingReference",
        Cac + "DocumentReference", Cac + "PricingReference", Cac + "OriginatorParty", Cac + "Delivery",
        Cac + "PaymentTerms", Cac + "AllowanceCharge", Cac + "TaxTotal", Cac + "WithholdingTaxTotal", Cac + "Item",
        Cac + "Price", Cac + "DeliveryTerms", Cac + "SubInvoiceLine", Cac + "ItemPriceExtension");

    private static readonly Dictionary<XName, int> HeaderTradeAgreement = Ranks(
        Ram + "BuyerReference", Ram + "SellerTradeParty", Ram + "BuyerTradeParty", Ram + "SalesAgentTradeParty",
        Ram + "BuyerRequisitionerTradeParty", Ram + "BuyerTaxRepresentativeTradeParty",
        Ram + "SellerTaxRepresentativeTradeParty", Ram + "ProductEndUserTradeParty",
        Ram + "ApplicableTradeDeliveryTerms", Ram + "SellerOrderReferencedDocument",
        Ram + "BuyerOrderReferencedDocument", Ram + "QuotationReferencedDocument", Ram + "ContractReferencedDocument",
        Ram + "DemandForecastReferencedDocument", Ram + "PromotionalDealReferencedDocument",
        Ram + "AdditionalReferencedDocument", Ram + "BuyerAgentTradeParty", Ram + "SpecifiedProcuringProject",
        Ram + "UltimateCustomerOrderReferencedDocument");

    private static readonly Dictionary<XName, int> HeaderTradeSettlement = Ranks(
        Ram + "CreditorReferenceTypeCode", Ram + "CreditorReferenceType", Ram + "CreditorReferenceIssuerID",
        Ram + "CreditorReferenceID", Ram + "PaymentReference", Ram + "TaxCurrencyCode", Ram + "InvoiceCurrencyCode",
        Ram + "PaymentCurrencyCode",
        Ram + "InvoiceIssuerReference", Ram + "InvoicerTradeParty", Ram + "InvoiceeTradeParty",
        Ram + "PayeeTradeParty", Ram + "PayerTradeParty", Ram + "TaxApplicableTradeCurrencyExchange",
        Ram + "InvoiceApplicableTradeCurrencyExchange", Ram + "PaymentApplicableTradeCurrencyExchange",
        Ram + "SpecifiedTradeSettlementPaymentMeans", Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod",
        Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedLogisticsServiceCharge",
        Ram + "SpecifiedTradePaymentTerms", Ram + "SpecifiedTradeSettlementHeaderMonetarySummation",
        Ram + "SpecifiedFinancialAdjustment", Ram + "InvoiceReferencedDocument", Ram + "LetterOfCreditReferencedDocument",
        Ram + "FactoringAgreementReferencedDocument", Ram + "FactoringListReferencedDocument",
        Ram + "PayableSpecifiedTradeAccountingAccount", Ram + "ReceivableSpecifiedTradeAccountingAccount",
        Ram + "PurchaseSpecifiedTradeAccountingAccount", Ram + "SalesSpecifiedTradeAccountingAccount",
        Ram + "SpecifiedTradeSettlementFinancialCard", Ram + "SpecifiedAdvancePayment", Ram + "UltimatePayeeTradeParty");

    private static readonly Dictionary<XName, int> LineTradeAgreement = Ranks(
        Ram + "BuyerReference", Ram + "BuyerRequisitionerTradeParty", Ram + "ApplicableTradeDeliveryTerms",
        Ram + "SellerOrderReferencedDocument", Ram + "BuyerOrderReferencedDocument",
        Ram + "QuotationReferencedDocument", Ram + "ContractReferencedDocument",
        Ram + "DemandForecastReferencedDocument", Ram + "PromotionalDealReferencedDocument",
        Ram + "AdditionalReferencedDocument", Ram + "GrossPriceProductTradePrice", Ram + "NetPriceProductTradePrice",
        Ram + "ItemSellerTradeParty", Ram + "UltimateCustomerOrderReferencedDocument",
        Ram + "EffectiveNetProductTradePrice");

    private static readonly Dictionary<XName, int> LineTradeSettlement = Ranks(
        Ram + "PaymentReference", Ram + "InvoiceIssuerReference", Ram + "ApplicableTradeTax",
        Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedLogisticsServiceCharge",
        Ram + "SpecifiedTradePaymentTerms", Ram + "SpecifiedTradeSettlementLineMonetarySummation",
        Ram + "SpecifiedFinancialAdjustment", Ram + "InvoiceReferencedDocument", Ram + "AdditionalReferencedDocument",
        Ram + "PayableSpecifiedTradeAccountingAccount", Ram + "ReceivableSpecifiedTradeAccountingAccount",
        Ram + "PurchaseSpecifiedTradeAccountingAccount", Ram + "SalesSpecifiedTradeAccountingAccount",
        Ram + "SpecifiedTradeSettlementFinancialCard");

    private static Dictionary<XName, int> Ranks(params XName[] names) =>
        names.Select((name, index) => (name, index)).ToDictionary(pair => pair.name, pair => pair.index);

    internal static byte[] Apply(byte[] xml, bool cii, XmlInputLimits limits)
    {
        var root = FrenchBoundedXml.Load(xml);
        if (cii)
        {
            var transaction = root.Elements(Cii + "SupplyChainTradeTransaction").Single();
            Order(transaction.Elements(Ram + "ApplicableHeaderTradeAgreement").Single(), HeaderTradeAgreement);
            Order(transaction.Elements(Ram + "ApplicableHeaderTradeSettlement").Single(), HeaderTradeSettlement);
            foreach (var line in transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem"))
            {
                Order(line.Elements(Ram + "SpecifiedLineTradeAgreement").Single(), LineTradeAgreement);
                Order(line.Elements(Ram + "SpecifiedLineTradeSettlement").Single(), LineTradeSettlement);
            }
        }
        else
        {
            var credit = root.Name.LocalName == "CreditNote";
            Order(root, credit ? CreditNote : Invoice);
            foreach (var line in root.Elements(Cac + (credit ? "CreditNoteLine" : "InvoiceLine")))
                Order(line, credit ? CreditNoteLine : InvoiceLine);
        }
        return FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
    }

    private static void Order(XElement parent, Dictionary<XName, int> ranks)
    {
        // Stable ordering retains the source order of repeated notes, references and lines.
        var children = parent.Elements().ToArray();
        var ordered = children.OrderBy(child => ranks.TryGetValue(child.Name, out var rank) ? rank :
            throw new InvalidDataException($"No grouped invoice sequence position for {child.Name} in {parent.Name}.")).ToArray();
        if (children.SequenceEqual(ordered)) return;
        foreach (var child in children) child.Remove();
        parent.Add(ordered);
    }
}
