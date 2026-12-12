// Checks published 1.4 prior invoice references for credit documents.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks header or detail-line prior references for published 1.4 credit types (BR-FR-CO-05).</summary>
public static class FrenchInvoice14CreditReferenceSupplement
{
    private static readonly HashSet<string> CreditTypes = new(StringComparer.Ordinal) { "261", "381", "396", "502", "503" };
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            bool cii = root.Name == Cii + "CrossIndustryInvoice";
            bool invoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            bool credit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !invoice && !credit) return Incomplete();
            var type = cii ? Value(One(One(root, Cii + "ExchangedDocument"), Ram + "TypeCode")) :
                Value(One(root, Cbc + (invoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")));
            if (type is null) return Incomplete();
            if (!CreditTypes.Contains(type)) return new(true, []);
            var transaction = cii ? One(root, Cii + "SupplyChainTradeTransaction") : null;
            var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;

            bool HasReference(XElement reference) => cii
                ? Value(One(reference, Ram + "IssuerAssignedID")) is not null &&
                  Value(One(One(reference, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString")) is not null
                : Value(One(reference, Cbc + "ID")) is not null && Value(One(reference, Cbc + "IssueDate")) is not null;
            var references = cii ? (settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).ToArray() :
                root.Elements(Cac + "BillingReference").SelectMany(r => r.Elements(Cac + "InvoiceDocumentReference")).ToArray();
            if (references.Length > 10000) return Incomplete();
            if (references.Any(HasReference)) return new(true, []);

            var documentId = cii ? null : Value(One(root, Cbc + "ID"));
            var lines = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).ToArray() :
                root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").ToArray();
            if (lines.Length > 10000) return Incomplete();
            int relevant = 0;
            var unknownSubtype = false;
            var ambiguous = false;
            foreach (var line in lines)
            {
                string? subtype = null;
                XElement[] prior = Array.Empty<XElement>();
                try
                {
                    if (cii)
                    {
                        subtype = Value(One(One(line, Ram + "AssociatedDocumentLineDocument"), Ram + "LineStatusReasonCode"));
                        prior = (One(line, Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? []).ToArray();
                    }
                    else
                    {
                        var billing = line.Elements(Cac + "BillingReference").ToArray();
                        var grouped = new List<XElement>();
                        var other = new List<XElement>();
                        foreach (var b in billing)
                        {
                            var reference = One(b, Cac + "InvoiceDocumentReference");
                            var hasMetadata = reference?.Element(Cbc + "DocumentStatusCode") is not null || b.Element(Cac + "BillingReferenceLine") is not null;
                            if (hasMetadata)
                            {
                                if (documentId is null || Value(One(reference, Cbc + "ID")) != documentId) throw new InvalidDataException("Ambiguous line group reference.");
                                grouped.Add(reference!);
                            }
                            else if (reference is not null) other.Add(reference);
                        }
                        if (grouped.Count > 1) throw new InvalidDataException("Ambiguous line group reference.");
                        subtype = Value(One(grouped.SingleOrDefault(), Cbc + "DocumentStatusCode"));
                        prior = other.ToArray();
                    }
                }
                catch (InvalidDataException) { ambiguous = true; continue; }
                if (subtype is "GROUP" or "INFORMATION") continue;
                if (subtype is not (null or "DETAIL")) { unknownSubtype = true; continue; }
                relevant++;
                if (!prior.Any(HasReference)) return Failure("BR-FR-CO-05", "A credit document needs a dated preceding invoice at header level or on each relevant detail line.");
            }
            return relevant == 0 || unknownSubtype || ambiguous ? Incomplete() : new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var elements = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (elements.Length > 1) throw new InvalidDataException("Ambiguous invoice field.");
        return elements.SingleOrDefault();
    }

    private static string? Value(XElement? element)
    {
        if (element?.HasElements == true) throw new InvalidDataException("An invoice field contains nested elements.");
        return element is null || string.IsNullOrWhiteSpace(element.Value) ? null : element.Value;
    }

    private static FrenchInvoice15BusinessResult Failure(string rule, string message) =>
        new(true, [new Issue("france-invoice-1.4", "error", message, rule)]);

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Credit references could not be established unambiguously.")]);
}
