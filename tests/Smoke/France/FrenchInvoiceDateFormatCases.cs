using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchInvoiceDateFormatCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string invoice = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100" xmlns:q="urn:un:unece:uncefact:data:standard:QualifiedDataType:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:IssueDateTime><u:DateTimeString format="102">20261210</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement>FIELDS</a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        const string badDue = "<a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString format=\"102\">19991231</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms>";
        const string taxPoint = "<a:ApplicableTradeTax><a:TaxPointDate><u:DateString{0}>19991231</u:DateString></a:TaxPointDate></a:ApplicableTradeTax>";
        var known = Evaluate(invoice, string.Format(taxPoint, " format=\"102\""));
        var unknown = Evaluate(invoice, string.Format(taxPoint, ""));
        var unknownWithIndependent = Evaluate(invoice, string.Format(taxPoint, "") + badDue);
        check(known.Complete && Errors(known) == 1 && !unknown.Complete && Errors(unknown) == 0 &&
              !unknownWithIndependent.Complete && Errors(unknownWithIndependent) == 1,
            "An absent CII date-string format is unknown and does not hide a separate date error");

        foreach (var (format, outside, boundary) in new[]
        {
            ("102", "19991231", "20000101"),
            ("203", "210001010000", "209912312359"),
            ("204", "19991231235959", "20000101000000"),
            ("205", "210001010000+1400", "209912312359-1200"),
            ("602", "2100", "2099")
        })
        {
            var field = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"" + format + "\">" + outside + "</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
            var invalidYear = Evaluate(invoice, field);
            var validYear = Evaluate(invoice, field.Replace(outside, boundary));
            check(invalidYear.Complete && Errors(invalidYear) == 1 && validYear.Complete && Errors(validYear) == 0,
                "CII date formats check the written year at both boundaries");
        }
        foreach (var (format, value) in new[] { ("209", "235959+1400"), ("209", "000000-1200"), ("502", "230000010000") })
        {
            var field = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"" + format + "\">" + value + "</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
            var timeOnly = Evaluate(invoice, field);
            check(timeOnly.Complete && Errors(timeOnly) == 0,
                "A valid time-only code carries no calendar year for BR-FR-03");
        }
        foreach (var (format, value) in new[] { ("209", "250000+0100"), ("209", "120000+1500"), ("502", "235960010000"), ("602", "0000"), ("602", "19999") })
        {
            var field = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"" + format + "\">" + value + "</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
            var malformed = Evaluate(invoice, field + badDue);
            check(!malformed.Complete && Errors(malformed) == 1,
                "A malformed time or year-only value remains incomplete without hiding an independent year error");
        }
        foreach (var format in new[] { "209", "502", "602", "unknown" })
        {
            var field = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"" + format + "\">19991231</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
            var result = Evaluate(invoice, field + badDue);
            check(!result.Complete && Errors(result) == 1,
                "An unresolved CII format remains incomplete without hiding an independent error");
        }

        var brokenContainer = "<a:BillingSpecifiedPeriod><a:StartDateTime/></a:BillingSpecifiedPeriod>";
        var badContents = "<a:BillingSpecifiedPeriod><a:StartDateTime><a:Unexpected/></a:StartDateTime></a:BillingSpecifiedPeriod>";
        var duplicateContents = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"102\">20261210</u:DateTimeString><u:DateTimeString format=\"102\">20261211</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
        foreach (var field in new[] { brokenContainer, badContents, duplicateContents })
        {
            var result = Evaluate(invoice, field + badDue);
            check(!result.Complete && Errors(result) == 1,
                "An empty or ambiguous CII date container cannot hide a separate invalid year");
        }

        var card = "<a:SpecifiedTradeSettlementFinancialCard><a:ValidFromDateTime>19991231</a:ValidFromDateTime></a:SpecifiedTradeSettlementFinancialCard>";
        var cardResult = Evaluate(invoice, card + badDue);
        check(!cardResult.Complete && Errors(cardResult) == 1,
            "An unformatted CTC card date remains incomplete without inferring its year");
        CardDateEvidence(check, invoice, badDue);
        var received = "<a:InvoiceReferencedDocument><a:FormattedReceivedDateTime><q:DateTimeString format=\"205\">199912312359-1200</q:DateTimeString></a:FormattedReceivedDateTime></a:InvoiceReferencedDocument>";
        check(Errors(Evaluate(invoice, received)) == 1,
            "Factur-X extended qualified reference dates retain their stated year");
        var ambiguousIssue = invoice.Replace("20261210</u:DateTimeString>", "19991231</u:DateTimeString>")
            .Replace("</r:ExchangedDocument>", "<a:IssueDateTime/></r:ExchangedDocument>").Replace("FIELDS", "");
        var identity = FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ambiguousIssue));
        check(!identity.Complete && Errors(identity) == 1,
            "A duplicate CII issue-date container stays incomplete and retains a unique invalid year");
        var yearOnlyIssue = Encoding.UTF8.GetBytes(invoice.Replace("format=\"102\">20261210", "format=\"602\">1999").Replace("FIELDS", ""));
        var yearOnlyIdentity = FrenchInvoice15IdentitySupplement.Check(yearOnlyIssue);
        check(!yearOnlyIdentity.Complete && Errors(yearOnlyIdentity) == 1,
            "A year-only issue date retains its invalid year while its required full-date mapping stays incomplete");

        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:IssueDate>2026-12-10</cbc:IssueDate><cac:OrderReference><cbc:IssueDate>1999-12-31Z</cbc:IssueDate></cac:OrderReference><cac:Delivery><cbc:ActualDeliveryDate>bad</cbc:ActualDeliveryDate></cac:Delivery></Invoice>""";
        var ublResult = FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ubl), false);
        var creditResult = FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ubl.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2")), false);
        var ublYearOnly = FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ubl.Replace("1999-12-31Z", "2100")), false);
        check(!ublResult.Complete && Errors(ublResult) == 1 && !creditResult.Complete && Errors(creditResult) == 1,
            "UBL invoice and credit-note dated references survive an unrelated unreadable date");
        check(!ublYearOnly.Complete && Errors(ublYearOnly) == 0,
            "A bare CII year-only representation is not inferred for a UBL XML date");
    }

    private static FrenchInvoice15BusinessResult Evaluate(string invoice, string fields) =>
        FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(invoice.Replace("FIELDS", fields)), false);

    private static void CardDateEvidence(Action<bool, string> check, string invoice, string badDue)
    {
        const string cardTemplate = "<a:SpecifiedTradeSettlementFinancialCard><a:ValidFromDateTime>VALUE</a:ValidFromDateTime></a:SpecifiedTradeSettlementFinancialCard>";
        byte[] Card(string input, string value, string extra = "") => Encoding.UTF8.GetBytes(input.Replace("FIELDS", cardTemplate.Replace("VALUE", value) + extra));
        static FrenchInvoiceContext15Evidence Facts(byte[] xml, string format, int? year = null) => new(null, null, null)
        {
            CardDateInputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml)),
            CardDateFormats = new Dictionary<int, string> { [0] = format },
            CardDateYears = year is int known ? new Dictionary<int, int> { [0] = known } : null
        };
        foreach (var (format, value, year, expected) in new (string, string, int?, bool)[]
        {
            ("4", "31121999", null, true), ("102", "20000101", null, false),
            ("2", "311299", 1999, true), ("3", "123199", 1999, true), ("101", "991231", 1999, true),
            ("105", "99365", 1999, true), ("609", "9912", 1999, true),
            ("106", "1231", 1999, true), ("107", "365", 1999, true), ("110", "31", 1999, true)
        })
        {
            var xml = Card(invoice, value);
            var result = FrenchInvoice15DateSupplement.CheckWithEvidence(xml, Facts(xml, format, year), false);
            check(result.Complete && (Errors(result) == 1) == expected,
                "Authenticated card-date format and year facts resolve their source-bound calendar year");
        }
        var ambiguous = Card(invoice, "991231", badDue);
        var noYear = FrenchInvoice15DateSupplement.CheckWithEvidence(ambiguous, Facts(ambiguous, "101"), false);
        var badYear = FrenchInvoice15DateSupplement.CheckWithEvidence(ambiguous, Facts(ambiguous, "101", 2000), false);
        var stale = FrenchInvoice15DateSupplement.CheckWithEvidence(ambiguous, Facts(ambiguous, "101", 1999) with { CardDateInputSha256 = new string('0', 64) }, false);
        var extra = FrenchInvoice15DateSupplement.CheckWithEvidence(ambiguous, Facts(ambiguous, "101", 1999) with
            { CardDateYears = new Dictionary<int, int> { [0] = 1999, [1] = 1999 } }, false);
        check(!noYear.Complete && Errors(noYear) == 1 && !badYear.Complete && Errors(badYear) == 1 &&
            !stale.Complete && Errors(stale) == 1 && !extra.Complete && Errors(extra) == 2,
            "Missing, conflicting, stale and unused card facts stay incomplete while independent errors survive");
        var unexpectedAttribute = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ambiguous).Replace("<a:ValidFromDateTime>", "<a:ValidFromDateTime format=\"102\">"));
        var contradictoryAttribute = FrenchInvoice15DateSupplement.CheckWithEvidence(unexpectedAttribute, Facts(unexpectedAttribute, "101", 1999), false);
        check(!contradictoryAttribute.Complete && Errors(contradictoryAttribute) == 1,
            "Card facts do not override unexpected source attributes, and independent date errors remain visible");
        var leap = Card(invoice, "00366");
        var invalidLeap = Card(invoice, "99366");
        check(FrenchInvoice15DateSupplement.CheckWithEvidence(leap, Facts(leap, "105", 2000), false).Complete &&
            !FrenchInvoice15DateSupplement.CheckWithEvidence(invalidLeap, Facts(invalidLeap, "105", 1999), false).Complete,
            "Ordinal card dates observe leap years without inferring a century");
        var twoCards = Encoding.UTF8.GetBytes(invoice.Replace("FIELDS", cardTemplate.Replace("VALUE", "31121999") + cardTemplate.Replace("VALUE", "20000101")));
        var partial = FrenchInvoice15DateSupplement.CheckWithEvidence(twoCards, Facts(twoCards, "4"), false);
        var all = FrenchInvoice15DateSupplement.CheckWithEvidence(twoCards, Facts(twoCards, "4") with
            { CardDateFormats = new Dictionary<int, string> { [0] = "4", [1] = "102" } }, false);
        check(!partial.Complete && Errors(partial) == 1 && all.Complete && Errors(all) == 1,
            "Card-date facts address individual elements in document order without suppressing independent errors");
    }

    private static int Errors(FrenchInvoice15BusinessResult result) => result.Issues.Count(i => i.Rule == "BR-FR-03" && i.Severity == "error");
}
