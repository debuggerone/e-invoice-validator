// Extracts the global-rebate reference mapping shared by French flows 1 and 10.1.

using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>The fields required by BR-FR-MAP-02; this is not a complete flow document.</summary>
public sealed record FrenchGlobalRebate15Fields(string InvoiceType, string PreviousInvoiceId, DateOnly PreviousInvoiceDate);

/// <summary>Maps a type 262 invoice's contract and period start to the public-flow reference fields.</summary>
public static class FrenchGlobalRebate15Mapping
{
    public static FrenchGlobalRebate15Fields Map(string invoiceType, string? contractReference, DateOnly? billingPeriodStart)
    {
        if (invoiceType != "262" || string.IsNullOrWhiteSpace(contractReference) || billingPeriodStart is null)
            throw new InvalidDataException("A type 262 credit requires a contract reference and billing-period start for the public flow.");
        return new("381", contractReference, billingPeriodStart.Value);
    }

    /// <summary>Reads only the fields needed for MAP-02 from a CII or UBL source.</summary>
    public static FrenchGlobalRebate15Fields Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XElement? type, contract, start;
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        if (isCii)
        {
            type = One(One(root, cii + "ExchangedDocument"), ram + "TypeCode");
            var transaction = One(root, cii + "SupplyChainTradeTransaction");
            contract = One(One(One(transaction, ram + "ApplicableHeaderTradeAgreement"), ram + "ContractReferencedDocument"), ram + "IssuerAssignedID");
            var period = One(One(transaction, ram + "ApplicableHeaderTradeSettlement"), ram + "BillingSpecifiedPeriod");
            var wrapper = One(period, ram + "StartDateTime");
            var starts = wrapper?.Elements().Where(e => e.Name == udt + "DateTimeString" || e.Name == udt + "DateTime").Take(2).ToArray() ?? [];
            if (starts.Length > 1) throw new InvalidDataException("The billing-period start is ambiguous.");
            start = starts.SingleOrDefault();
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            type = One(root, cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
            contract = One(One(root, cac + "ContractDocumentReference"), cbc + "ID");
            start = One(One(root, cac + "InvoicePeriod"), cbc + "StartDate");
        }
        else throw new InvalidDataException("Expected a CII or UBL invoice.");
        if (start is null || start.HasElements) throw new InvalidDataException("The billing-period start is missing or invalid.");
        DateOnly date;
        if (isCii)
        {
            if (!FrenchInvoice15DateSupplement.TryReadCiiDateTime(start, out date))
                throw new InvalidDataException("The billing-period start is missing or invalid.");
        }
        else
        {
            if (!FrenchInvoice15DateSupplement.TryReadUblDate(start, out date))
                throw new InvalidDataException("The billing-period start is missing or invalid.");
        }
        return Map(Text(type), Text(contract), date);
    }

    /// <summary>Reads MAP-02 fields and refuses to discard different preceding-document references.</summary>
    public static FrenchGlobalRebate15Fields ReadForFlow(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException("Invoice input exceeds its limit.");
        var snapshot = (byte[])xml.Clone();
        var mapped = Read(snapshot);
        var root = FrenchBoundedXml.Load(snapshot);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        var transaction = isCii ? One(root, cii + "SupplyChainTradeTransaction") : null;
        var settlement = isCii ? One(transaction, ram + "ApplicableHeaderTradeSettlement") : null;
        EnsureNoUnmappedReferenceContent(root, transaction, settlement, isCii);
        var references = FrenchCorrection15Supplement.ReadReferences(root, transaction, settlement, isCii);
        if (references.Any(reference => reference.Item1 != mapped.PreviousInvoiceId || reference.Item2 != mapped.PreviousInvoiceDate))
            throw new InvalidDataException("Global-rebate mapping would discard a different preceding reference.");
        return mapped;
    }

    private static void EnsureNoUnmappedReferenceContent(XElement root, XElement? transaction, XElement? settlement, bool cii)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        if (cii)
        {
            var references = (settlement?.Elements(ram + "InvoiceReferencedDocument") ?? [])
                .Concat((transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .SelectMany(line => One(line, ram + "SpecifiedLineTradeSettlement")?.Elements(ram + "InvoiceReferencedDocument") ?? []));
            foreach (var reference in references)
            {
                if (reference.Attributes().Any(a => !a.IsNamespaceDeclaration) || reference.Elements().Any(e => e.Name != ram + "IssuerAssignedID" && e.Name != ram + "FormattedIssueDateTime"))
                    throw new InvalidDataException("A source reference contains fields that MAP-02 cannot preserve.");
                var id = One(reference, ram + "IssuerAssignedID");
                var dateContainer = One(reference, ram + "FormattedIssueDateTime");
                var date = One(dateContainer, qdt + "DateTimeString");
                if (id is null || dateContainer is null || date is null || id.Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    dateContainer.Attributes().Any(a => !a.IsNamespaceDeclaration) || dateContainer.Elements().Any(e => e.Name != qdt + "DateTimeString") ||
                    date.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "format"))
                    throw new InvalidDataException("A source reference contains fields that MAP-02 cannot preserve.");
            }
        }
        else
        {
            var documentId = (string?)One(root, cbc + "ID");
            var billings = root.Elements(cac + "BillingReference").Select(b => (Billing: b, Line: false)).Concat(
                root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine")
                    .SelectMany(line => line.Elements(cac + "BillingReference").Select(b => (Billing: b, Line: true))));
            foreach (var (billing, isLine) in billings)
            {
                var reference = One(billing, cac + "InvoiceDocumentReference");
                var hasGroupMetadata = reference?.Element(cbc + "DocumentStatusCode") is not null || billing.Element(cac + "BillingReferenceLine") is not null;
                if (isLine && hasGroupMetadata)
                {
                    if (reference is null) throw new InvalidDataException("A line reference cannot be distinguished from group metadata.");
                    var parent = One(billing, cac + "BillingReferenceLine");
                    if (documentId is null || (string?)One(reference, cbc + "ID") != documentId || reference.Element(cbc + "IssueDate") is not null ||
                        billing.Attributes().Any(a => !a.IsNamespaceDeclaration) || billing.Elements().Any(e => e.Name != cac + "InvoiceDocumentReference" && e.Name != cac + "BillingReferenceLine") ||
                        reference.Attributes().Any(a => !a.IsNamespaceDeclaration) || reference.Elements().Any(e => e.Name != cbc + "ID" && e.Name != cbc + "DocumentStatusCode") ||
                        reference.Elements().Any(e => e.HasElements || e.Attributes().Any(a => !a.IsNamespaceDeclaration)) ||
                        (parent is not null && (parent.Attributes().Any(a => !a.IsNamespaceDeclaration) || parent.Elements().Any(e => e.Name != cbc + "ID") ||
                            One(parent, cbc + "ID") is not { } parentId || parentId.HasElements || parentId.Attributes().Any(a => !a.IsNamespaceDeclaration))))
                        throw new InvalidDataException("A line reference cannot be distinguished from group metadata.");
                    _ = One(reference, cbc + "DocumentStatusCode");
                    continue;
                }
                if (reference is null || billing.Attributes().Any(a => !a.IsNamespaceDeclaration) || billing.Elements().Any(e => e.Name != cac + "InvoiceDocumentReference") ||
                    reference.Attributes().Any(a => !a.IsNamespaceDeclaration) || reference.Elements().Any(e => e.Name != cbc + "ID" && e.Name != cbc + "IssueDate") ||
                    reference.Elements().Any(e => e.Attributes().Any(a => !a.IsNamespaceDeclaration)))
                    throw new InvalidDataException("A source reference contains fields that MAP-02 cannot preserve.");
            }
        }
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (fields.Length > 1) throw new InvalidDataException("An input field is ambiguous.");
        return fields.SingleOrDefault();
    }

    private static string Text(XElement? field)
    {
        if (field is null || field.HasElements || string.IsNullOrWhiteSpace(field.Value))
            throw new InvalidDataException("A required input field is missing or invalid.");
        return field.Value;
    }
}
