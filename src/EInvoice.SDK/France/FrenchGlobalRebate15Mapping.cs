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

    /// <summary>Reads the MAP-02 fields for a flow conversion.</summary>
    /// <remarks>Existing references remain in the captured source and are retained by the flow mapper.</remarks>
    public static FrenchGlobalRebate15Fields ReadForFlow(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException("Invoice input exceeds its limit.");
        return Read((byte[])xml.Clone());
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
