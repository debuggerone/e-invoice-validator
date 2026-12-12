// Checks the year range for mapped French invoice dates.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-03 on the mapped UBL and CII invoice date fields.</summary>
public static class FrenchInvoice15DateSupplement
{
    // Date-bearing RAM containers found in the supported CII schemas. A
    // malformed or empty container must not disappear from the assessment.
    private static readonly HashSet<string> CiiDateContainers = new(StringComparer.Ordinal)
    {
        "ActualDateTime", "BasisDateTime", "BestBeforeDateTime", "BillStartDateTime", "ChangedDateTime",
        "CompleteDateTime", "ContentDateTime", "ConversionRateDateTime", "CreationDateTime", "DueDateDateTime",
        "DueDateTime", "EarliestOccurrenceDateTime", "EndDateTime", "ExpiryDate", "ExpiryDateTime",
        "FirstVersionIssueDateTime", "FormattedCancellationAnnouncedLaunchDateTime", "FormattedIssueDateTime",
        "FormattedLatestProductDataChangeDateTime", "FormattedReceivedDateTime", "InvoiceDateTime", "IssueDateTime",
        "LatestOccurrenceDateTime", "NextInvoiceDateTime", "OccurrenceDateTime", "ReceiptDateTime",
        "RevisionDateTime", "SellByDateTime", "StartDateTime", "TaxPointDate", "ValueDateTime"
    };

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
            var complete = true;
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
                // Other mapped dates (for example purchase-order and contract dates)
                // use the same UN/CEFACT date-time containers. The rule applies to
                // every date, not just the fields listed above.
                dates.AddRange(root.Descendants().Where(e => (e.Name == udt + "DateTimeString" || e.Name == qdt + "DateTimeString" ||
                    e.Name == udt + "DateString" || e.Name == qdt + "DateString" ||
                    e.Name == udt + "Date" || e.Name == udt + "DateTime") &&
                    (includeIssueDate || !e.Ancestors().Any(a => a.Name == ram + "IssueDateTime" && a.Parent?.Name == cii + "ExchangedDocument"))).Except(dates).ToArray());
                foreach (var container in root.Descendants().Where(e => e.Name.Namespace == ram && CiiDateContainers.Contains(e.Name.LocalName) &&
                    (includeIssueDate || e.Name != ram + "IssueDateTime" || e.Parent?.Name != cii + "ExchangedDocument")))
                {
                    var children = container.Elements().Take(2).ToArray();
                    if (children.Length != 1 || (children[0].Name != udt + "DateTimeString" && children[0].Name != qdt + "DateTimeString" &&
                        children[0].Name != udt + "DateString" && children[0].Name != qdt + "DateString" &&
                        children[0].Name != udt + "Date" && children[0].Name != udt + "DateTime")) complete = false;
                }
                // In the CTC CII schema this card field is a date-only string,
                // but its format is not identified by the field or schema.
                if (root.Descendants(ram + "ValidFromDateTime").Any(e =>
                    e.Parent?.Name == ram + "ApplicableTradeSettlementFinancialCard" || e.Parent?.Name == ram + "SpecifiedTradeSettlementFinancialCard"))
                    complete = false;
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
                dates.AddRange(root.Descendants().Where(e => e.Name.Namespace == cbc && e.Name.LocalName.EndsWith("Date", StringComparison.Ordinal) &&
                    (includeIssueDate || e.Parent != root || e.Name != cbc + "IssueDate")).Except(dates).ToArray());
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            foreach (var field in dates)
            {
                if (!TryReadYear(field, ciiDocument, out var year))
                {
                    complete = false;
                    continue;
                }
                if (year is >= 2000 and <= 2099) continue;
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                issues.Add(new Issue("france-invoice-1.5", "error", "Invoice date year must be between 2000 and 2099.", "BR-FR-03"));
            }
            if (!complete)
            {
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                issues.Add(new Issue("france-invoice-1.5", "information", "At least one mapped invoice date could not be checked."));
            }
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Mapped invoice dates could not be checked.")]);
        }
    }
    internal static bool TryReadUblDate(XElement field, out DateOnly date)
    {
        date = default;
        if (!TryReadYear(field, false, out _)) return false;
        date = DateOnly.FromDateTime(XmlConvert.ToDateTimeOffset(field.Value).DateTime);
        return true;
    }

    internal static bool TryReadCiiDateTime(XElement field, out DateOnly date)
    {
        date = default;
        if (field.Name.LocalName == "DateTime")
        {
            if (!TryReadYear(field, true, out _)) return false;
            date = DateOnly.FromDateTime(XmlConvert.ToDateTimeOffset(field.Value).DateTime);
            return true;
        }
        return field.Name.LocalName == "DateTimeString" && !field.HasElements &&
            (string?)field.Attribute("format") == "102" &&
            DateOnly.TryParseExact(field.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    // Native XML date values preserve the year written in the document even
    // when an offset would move the instant across a year boundary.
    internal static bool TryReadYear(XElement field, bool ciiDocument, out int year)
    {
        year = 0;
        if (field.HasElements) return false;
        var nativeDate = !ciiDocument || field.Name.LocalName == "Date";
        var nativeDateTime = ciiDocument && field.Name.LocalName == "DateTime";
        if (nativeDate || nativeDateTime)
        {
            var pattern = nativeDate
                ? @"^[0-9]{4}-[0-9]{2}-[0-9]{2}(?:Z|[+-][0-9]{2}:[0-9]{2})?$"
                : @"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:[0-9]{2})?$";
            if (!Regex.IsMatch(field.Value, pattern, RegexOptions.CultureInvariant)) return false;
            try
            {
                var parsed = XmlConvert.ToDateTimeOffset(field.Value);
                year = parsed.Year;
                return true;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException) { return false; }
        }
        if ((string?)field.Attribute("format") == "205")
        {
            // AFNOR's EXTENDED date-format list defines CCYYMMDDHHMMZHHMM.
            var value = field.Value;
            if (!Regex.IsMatch(value, @"^[0-9]{12}[+-][0-9]{4}$", RegexOptions.CultureInvariant)) return false;
            var normalized = value[..15] + ":" + value[15..];
            if (!DateTimeOffset.TryParseExact(normalized, "yyyyMMddHHmmzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var offsetDate)) return false;
            year = offsetDate.Year;
            return true;
        }
        var format = (string?)field.Attribute("format") switch
        {
            "102" => "yyyyMMdd",
            "203" => "yyyyMMddHHmm",
            "204" => "yyyyMMddHHmmss",
            _ => null
        };
        if (format is null || !DateTime.TryParseExact(field.Value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return false;
        year = date.Year;
        return true;
    }

}
