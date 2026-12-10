// Checks prior invoice references required for French credit documents.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mapped contract, billing period and prior-invoice requirements for selected French document types.</summary>
public static class FrenchInvoice15CreditReference
{
    private static readonly HashSet<string> CreditTypes = new(StringComparer.Ordinal) { "261", "381", "396", "502", "503" };

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            string? type;
            bool headerReference;
            int headerReferenceCount;
            bool contractPresent;
            bool billingPeriodPresent;
            (string? Subtype, bool HasReference)[] lines;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                type = (string?)root.Element(cii + "ExchangedDocument")?.Element(ram + "TypeCode");
                var transaction = root.Element(cii + "SupplyChainTradeTransaction");
                bool HasReference(XElement reference) => !string.IsNullOrWhiteSpace((string?)reference.Element(ram + "IssuerAssignedID")) &&
                    !string.IsNullOrWhiteSpace((string?)reference.Element(ram + "FormattedIssueDateTime")?.Element(qdt + "DateTimeString"));
                var settlement = transaction?.Element(ram + "ApplicableHeaderTradeSettlement");
                var references = (settlement?.Elements(ram + "InvoiceReferencedDocument") ?? []).ToArray();
                headerReferenceCount = references.Length;
                headerReference = references.Any(HasReference);
                contractPresent = !string.IsNullOrWhiteSpace((string?)transaction?.Element(ram + "ApplicableHeaderTradeAgreement")?.Element(ram + "ContractReferencedDocument")?.Element(ram + "IssuerAssignedID"));
                billingPeriodPresent = (settlement?.Elements(ram + "BillingSpecifiedPeriod") ?? []).Any(p => p.Elements().Any(e =>
                    (e.Name == ram + "StartDateTime" || e.Name == ram + "EndDateTime") && !string.IsNullOrWhiteSpace(e.Value)));
                lines = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).Select(line =>
                    ((string?)line.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineStatusReasonCode"),
                     (line.Element(ram + "SpecifiedLineTradeSettlement")?.Elements(ram + "InvoiceReferencedDocument") ?? []).Any(HasReference))).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                type = (string?)root.Element(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                var documentId = (string?)root.Element(cbc + "ID");
                bool HasReference(XElement reference) => !string.IsNullOrWhiteSpace((string?)reference.Element(cbc + "ID")) &&
                    !string.IsNullOrWhiteSpace((string?)reference.Element(cbc + "IssueDate"));
                var references = root.Elements(cac + "BillingReference").SelectMany(r => r.Elements(cac + "InvoiceDocumentReference")).ToArray();
                headerReferenceCount = references.Length;
                headerReference = references.Any(HasReference);
                if (type is not null && CreditTypes.Contains(type) && !headerReference && string.IsNullOrWhiteSpace(documentId)) return Incomplete();
                contractPresent = root.Elements(cac + "ContractDocumentReference").Any(r => !string.IsNullOrWhiteSpace((string?)r.Element(cbc + "ID")));
                billingPeriodPresent = root.Elements(cac + "InvoicePeriod").Any(p => p.Elements().Any(e =>
                    (e.Name == cbc + "StartDate" || e.Name == cbc + "EndDate") && !string.IsNullOrWhiteSpace(e.Value)));
                lines = root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine").Select(line =>
                {
                    var refs = line.Elements(cac + "BillingReference").SelectMany(r => r.Elements(cac + "InvoiceDocumentReference")).ToArray();
                    bool IsGroupReference(XElement reference) => (string?)reference.Element(cbc + "ID") == documentId &&
                        (reference.Element(cbc + "DocumentStatusCode") is not null ||
                         reference.Parent?.Element(cac + "BillingReferenceLine")?.Element(cbc + "ID") is not null);
                    var subtype = refs.Where(IsGroupReference)
                        .SelectMany(r => r.Elements(cbc + "DocumentStatusCode")).Take(2).ToArray();
                    if (subtype.Length > 1) throw new InvalidDataException("Ambiguous line subtype.");
                    return ((string?)subtype.SingleOrDefault(), refs.Where(r => !IsGroupReference(r)).Any(HasReference));
                }).ToArray();
            }
            else return Incomplete();
            if (string.IsNullOrWhiteSpace(type)) return Incomplete();
            if (type == "262" && (!contractPresent || !billingPeriodPresent)) return new(true,
                [new Issue("france-invoice-1.5", "error", "A global rebate credit requires a contract reference and billing period.", "BR-FR-CO-03")]);
            if (type is "384" or "471" or "472" or "473") return headerReferenceCount == 1 && headerReference ? new(true, []) : new(true,
                [new Issue("france-invoice-1.5", "error", "A corrective invoice requires exactly one dated preceding invoice reference.", "BR-FR-CO-04")]);
            if (!CreditTypes.Contains(type) || headerReference) return new(true, []);
            var relevant = lines.Where(l => string.IsNullOrWhiteSpace(l.Subtype) || l.Subtype == "DETAIL").ToArray();
            if (relevant.Length == 0) return Incomplete();
            return relevant.All(l => l.HasReference) ? new(true, []) : new(true,
                [new Issue("france-invoice-1.5", "error", "A credit document needs a dated preceding invoice at header level or on each relevant detail line.", "BR-FR-CO-05")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Credit references could not be established unambiguously.")]);
}
