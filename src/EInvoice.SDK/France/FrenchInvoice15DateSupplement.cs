// Checks the year range for mapped French invoice dates.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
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

    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool includeIssueDate = true) => CheckWithEvidence(xml, null, includeIssueDate);

    /// <summary>Checks invoice dates with caller-authenticated, invoice-bound CII card-date format and year facts.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchInvoiceContext15Evidence? context, bool includeIssueDate = true)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            xml = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var dates = new List<XElement>();
            var cardDates = Array.Empty<XElement>();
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
                // The schema supplies a date-only string but does not encode its format.
                cardDates = root.Descendants(ram + "ValidFromDateTime").Where(e =>
                    e.Parent?.Name == ram + "ApplicableTradeSettlementFinancialCard" || e.Parent?.Name == ram + "SpecifiedTradeSettlementFinancialCard").Take(10001).ToArray();
                if (cardDates.Length > 10000) throw new InvalidDataException();
                if (cardDates.Any(e => e.Parent!.Elements(ram + "ValidFromDateTime").Take(2).Count() > 1)) complete = false;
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
            void CheckYear(int year)
            {
                if (year is < 2000 or > 2099)
                    issues.Add(new Issue("france-invoice-1.5", "error", "Invoice date year must be between 2000 and 2099.", "BR-FR-03"));
            }
            foreach (var field in dates)
            {
                if (ciiDocument && field.Name.LocalName == "DateTimeString" && ((string?)field.Attribute("format") is "209" or "502"))
                {
                    if (!TryReadTimeOnly(field)) complete = false;
                    continue;
                }
                if (!TryReadYear(field, ciiDocument, out var year))
                {
                    complete = false;
                    continue;
                }
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                CheckYear(year);
            }
            var hasCardEvidence = context?.CardDateInputSha256 is not null || context?.CardDateFormats is not null || context?.CardDateYears is not null;
            var bound = hasCardEvidence && context?.CardDateFormats is not null && context.CardDateFormats.Count is > 0 and <= 10000 &&
                (context.CardDateYears?.Count ?? 0) <= 10000 &&
                string.Equals(context.CardDateInputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase);
            if (hasCardEvidence && !bound) complete = false;
            if (bound && (context!.CardDateFormats!.Keys.Any(i => i < 0 || i >= cardDates.Length) ||
                (context.CardDateYears?.Keys.Any(i => i < 0 || i >= cardDates.Length || !context!.CardDateFormats!.ContainsKey(i)) ?? false))) complete = false;
            for (var i = 0; i < cardDates.Length; i++)
            {
                int? suppliedYear = null;
                if (bound && context!.CardDateYears is not null && context.CardDateYears.TryGetValue(i, out var yearFact)) suppliedYear = yearFact;
                if (!bound || !context!.CardDateFormats!.TryGetValue(i, out var format) ||
                    !TryReadCardYear(cardDates[i], format, suppliedYear, out var year))
                { complete = false; continue; }
                if (issues.Count >= 1000) return new(false, issues.AsReadOnly());
                CheckYear(year);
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
        if (field.Name.LocalName != "DateTimeString" || field.HasElements) return false;
        var format = (string?)field.Attribute("format");
        if (format == "102")
            // The authenticated 1.4 CII date rule permits XML whitespace
            // around YYYYMMDD, but not within the date itself.
            return DateOnly.TryParseExact(field.Value.Trim(' ', '\t', '\r', '\n'), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        if (format == "205")
        {
            var value = field.Value;
            if (!Regex.IsMatch(value, @"^[0-9]{12}[+-][0-9]{4}$", RegexOptions.CultureInvariant)) return false;
            var normalized = value[..15] + ":" + value[15..];
            if (!DateTimeOffset.TryParseExact(normalized, "yyyyMMddHHmmzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var offsetDate)) return false;
            date = DateOnly.FromDateTime(offsetDate.DateTime);
            return true;
        }
        var pattern = format switch { "203" => "yyyyMMddHHmm", "204" => "yyyyMMddHHmmss", _ => null };
        if (pattern is null || !DateTime.TryParseExact(field.Value, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp)) return false;
        date = DateOnly.FromDateTime(timestamp);
        return true;
    }

    // UN/CEFACT 209 and 502 encode only a clock time or time interval,
    // respectively. They contain no calendar year to which BR-FR-03 applies.
    private static bool TryReadTimeOnly(XElement field)
    {
        if (field.HasElements) return false;
        var value = field.Value;
        if ((string?)field.Attribute("format") == "209")
        {
            if (!Regex.IsMatch(value, @"^[0-9]{6}[+-][0-9]{4}$", RegexOptions.CultureInvariant)) return false;
            var normalized = "20000101" + value[..9] + ":" + value[9..];
            return DateTimeOffset.TryParseExact(normalized, "yyyyMMddHHmmsszzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }
        return (string?)field.Attribute("format") == "502" && value.Length == 12 && value.All(char.IsAsciiDigit) &&
            TimeOnly.TryParseExact(value[..6], "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
            TimeOnly.TryParseExact(value[6..], "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static bool TryReadCardYear(XElement field, string? format, int? suppliedYear, out int year)
    {
        year = 0;
        if (field.HasElements || field.Attributes().Any(a => !a.IsNamespaceDeclaration) ||
            field.Value.Length > 8 || !field.Value.All(char.IsAsciiDigit)) return false;
        var value = field.Value;
        if (format is "4" or "102")
        {
            var pattern = format == "4" ? "ddMMyyyy" : "yyyyMMdd";
            if (!DateOnly.TryParseExact(value, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ||
                (suppliedYear is not null && suppliedYear != parsed.Year)) return false;
            year = parsed.Year;
            return true;
        }
        if (suppliedYear is not (>= 1 and <= 9999)) return false;
        var fullYear = suppliedYear.Value;
        var yearText = fullYear.ToString("D4", CultureInfo.InvariantCulture);
        if (format is "2" or "3")
        {
            if (value.Length != 6 || value[4..] != yearText[2..]) return false;
            var pattern = format == "2" ? "ddMMyyyy" : "MMddyyyy";
            if (!DateOnly.TryParseExact(value[..4] + yearText, pattern, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        }
        else if (format == "101")
        {
            if (value.Length != 6 || value[..2] != yearText[2..] ||
                !DateOnly.TryParseExact(yearText + value[2..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        }
        else if (format is "105" or "107")
        {
            var digits = format == "105" ? 5 : 3;
            if (value.Length != digits || (format == "105" && value[..2] != yearText[2..]) ||
                !int.TryParse(value[^3..], NumberStyles.None, CultureInfo.InvariantCulture, out var day) ||
                day < 1 || day > (DateTime.IsLeapYear(fullYear) ? 366 : 365)) return false;
        }
        else if (format == "609")
        {
            if (value.Length != 4 || value[..2] != yearText[2..] ||
                !int.TryParse(value[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var month) || month is < 1 or > 12) return false;
        }
        else if (format == "106")
        {
            if (value.Length != 4 || !DateOnly.TryParseExact(yearText + value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        }
        else if (format == "110")
        {
            if (value.Length != 2 || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day is < 1 or > 31) return false;
        }
        else return false;
        year = fullYear;
        return true;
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
        if ((string?)field.Attribute("format") == "602")
        {
            return field.Value.Length == 4 && field.Value.All(char.IsAsciiDigit) &&
                int.TryParse(field.Value, NumberStyles.None, CultureInfo.InvariantCulture, out year) && year > 0;
        }
        var format = (string?)field.Attribute("format") switch
        {
            "102" => "yyyyMMdd",
            "203" => "yyyyMMddHHmm",
            "204" => "yyyyMMddHHmmss",
            _ => null
        };
        var text = (string?)field.Attribute("format") == "102" ? field.Value.Trim(' ', '\t', '\r', '\n') : field.Value;
        if (format is null || !DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return false;
        year = date.Year;
        return true;
    }

}
