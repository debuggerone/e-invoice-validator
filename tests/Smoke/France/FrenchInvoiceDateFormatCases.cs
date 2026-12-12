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
            ("205", "210001010000+1400", "209912312359-1200")
        })
        {
            var field = "<a:BillingSpecifiedPeriod><a:StartDateTime><u:DateTimeString format=\"" + format + "\">" + outside + "</u:DateTimeString></a:StartDateTime></a:BillingSpecifiedPeriod>";
            var invalidYear = Evaluate(invoice, field);
            var validYear = Evaluate(invoice, field.Replace(outside, boundary));
            check(invalidYear.Complete && Errors(invalidYear) == 1 && validYear.Complete && Errors(validYear) == 0,
                "CII date formats check the written year at both boundaries");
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
        var received = "<a:InvoiceReferencedDocument><a:FormattedReceivedDateTime><q:DateTimeString format=\"205\">199912312359-1200</q:DateTimeString></a:FormattedReceivedDateTime></a:InvoiceReferencedDocument>";
        check(Errors(Evaluate(invoice, received)) == 1,
            "Factur-X extended qualified reference dates retain their stated year");
        var ambiguousIssue = invoice.Replace("20261210</u:DateTimeString>", "19991231</u:DateTimeString>")
            .Replace("</r:ExchangedDocument>", "<a:IssueDateTime/></r:ExchangedDocument>").Replace("FIELDS", "");
        var identity = FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(ambiguousIssue));
        check(!identity.Complete && Errors(identity) == 1,
            "A duplicate CII issue-date container stays incomplete and retains a unique invalid year");

        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:IssueDate>2026-12-10</cbc:IssueDate><cac:OrderReference><cbc:IssueDate>1999-12-31Z</cbc:IssueDate></cac:OrderReference><cac:Delivery><cbc:ActualDeliveryDate>bad</cbc:ActualDeliveryDate></cac:Delivery></Invoice>""";
        var ublResult = FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ubl), false);
        var creditResult = FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(ubl.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2")), false);
        check(!ublResult.Complete && Errors(ublResult) == 1 && !creditResult.Complete && Errors(creditResult) == 1,
            "UBL invoice and credit-note dated references survive an unrelated unreadable date");
    }

    private static FrenchInvoice15BusinessResult Evaluate(string invoice, string fields) =>
        FrenchInvoice15DateSupplement.Check(Encoding.UTF8.GetBytes(invoice.Replace("FIELDS", fields)), false);

    private static int Errors(FrenchInvoice15BusinessResult result) => result.Issues.Count(i => i.Rule == "BR-FR-03" && i.Severity == "error");
}
