// Checks the year range for mapped French invoice dates.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-03 on the mapped UBL and CII invoice date fields.</summary>
public static class FrenchInvoice15DateSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool includeIssueDate = true)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var dates = new List<XElement>();
            var ciiDocument = root.Name == cii + "CrossIndustryInvoice";
            if (ciiDocument)
            {
                if (includeIssueDate) dates.AddRange(root.Elements(cii + "ExchangedDocument").Elements(ram + "IssueDateTime").Elements(udt + "DateTimeString"));
                var transaction = root.Element(cii + "SupplyChainTradeTransaction");
                var header = transaction?.Elements(ram + "ApplicableHeaderTradeSettlement") ?? [];
                var lines = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).ToArray();
                var settlements = header.Concat(lines.SelectMany(l => l.Elements(ram + "SpecifiedLineTradeSettlement"))).ToArray();
                dates.AddRange(header.SelectMany(s => s.Elements(ram + "SpecifiedTradePaymentTerms")).Elements(ram + "DueDateDateTime").Elements(udt + "DateTimeString"));
                dates.AddRange(settlements.SelectMany(s => s.Elements(ram + "InvoiceReferencedDocument")).Elements(ram + "FormattedIssueDateTime").Elements(qdt + "DateTimeString"));
                dates.AddRange(settlements.SelectMany(s => s.Elements(ram + "BillingSpecifiedPeriod")).SelectMany(p => p.Elements().Where(e => e.Name == ram + "StartDateTime" || e.Name == ram + "EndDateTime")).Elements(udt + "DateTimeString"));
                var deliveries = (transaction?.Elements(ram + "ApplicableHeaderTradeDelivery") ?? []).Concat(lines.SelectMany(l => l.Elements(ram + "SpecifiedLineTradeDelivery")));
                dates.AddRange(deliveries.SelectMany(d => d.Elements(ram + "ActualDeliverySupplyChainEvent")).Elements(ram + "OccurrenceDateTime").Elements(udt + "DateTimeString"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                if (includeIssueDate) dates.AddRange(root.Elements(cbc + "IssueDate"));
                dates.AddRange(root.Elements(cbc + "DueDate"));
                dates.AddRange(root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate"));
                var levels = new[] { root }.Concat(root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine")).ToArray();
                dates.AddRange(levels.SelectMany(l => l.Elements(cac + "BillingReference")).Elements(cac + "InvoiceDocumentReference").Elements(cbc + "IssueDate"));
                dates.AddRange(levels.SelectMany(l => l.Elements(cac + "Delivery")).Elements(cbc + "ActualDeliveryDate"));
                dates.AddRange(levels.SelectMany(l => l.Elements(cac + "InvoicePeriod")).SelectMany(p => p.Elements().Where(e => e.Name == cbc + "StartDate" || e.Name == cbc + "EndDate")));
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = true;
            foreach (var field in dates)
            {
                if (field.HasElements || (ciiDocument && (string?)field.Attribute("format") != "102") ||
                    !DateOnly.TryParseExact(field.Value, ciiDocument ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    complete = false;
                    continue;
                }
                if (date.Year is >= 2000 and <= 2099) continue;
                if (issues.Count >= 1000) throw new InvalidDataException("Too many invoice-date findings.");
                issues.Add(new Issue("france-invoice-1.5", "error", "Invoice date year must be between 2000 and 2099.", "BR-FR-03"));
            }
            if (!complete)
            {
                if (issues.Count >= 1000) throw new InvalidDataException("Too many invoice-date findings.");
                issues.Add(new Issue("france-invoice-1.5", "information", "At least one mapped invoice date could not be checked."));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Mapped invoice dates could not be checked.")]);
        }
    }
}
