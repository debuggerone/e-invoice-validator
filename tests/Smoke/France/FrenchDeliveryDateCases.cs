using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchDeliveryDateCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:IssueDate>2027-09-10</cbc:IssueDate><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cac:Delivery><cbc:ActualDeliveryDate>2027-09-08</cbc:ActualDeliveryDate></cac:Delivery></cac:InvoiceLine><cac:InvoiceLine><cbc:ID>L2</cbc:ID><cac:Delivery><cbc:ActualDeliveryDate>2027-09-09</cbc:ActualDeliveryDate></cac:Delivery></cac:InvoiceLine></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocument><a:IssueDateTime><u:DateTimeString format="102">20270910</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>L1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeDelivery><a:ActualDeliverySupplyChainEvent><a:OccurrenceDateTime><u:DateTimeString format="102">20270908</u:DateTimeString></a:OccurrenceDateTime></a:ActualDeliverySupplyChainEvent></a:SpecifiedLineTradeDelivery></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>L2</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeDelivery><a:ActualDeliverySupplyChainEvent><a:OccurrenceDateTime><u:DateTimeString format="102">20270909</u:DateTimeString></a:OccurrenceDateTime></a:ActualDeliverySupplyChainEvent></a:SpecifiedLineTradeDelivery></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        foreach (var input in new[] { ubl, cii })
        {
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var facts = new FrenchDeliveryDates15Evidence(hash, true, [new("L1", new DateOnly(2027, 9, 8)), new("L2", new DateOnly(2027, 9, 9))]);
            var context = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 10), "380", false, null, null, null, null, null, null, false, null, true, []) { DeliveryDates = facts };
            var both = FrenchDeliveryDate15.Check(bytes, context);
            var different = FrenchDeliveryDate15.Check(bytes, context with { DeliveryDates = facts with { Deliveries = [new("L1", new DateOnly(2027, 9, 7)), new("L2", new DateOnly(2027, 9, 9))] } });
            var incomplete = FrenchDeliveryDate15.Check(bytes, context with { DeliveryDates = facts with { AllDeliveriesProvided = false, Deliveries = [new("L1", new DateOnly(2027, 9, 7))] } });
            var wrongHash = FrenchDeliveryDate15.Check(bytes, context with { DeliveryDates = facts with { InputSha256 = new string('0', 64) } });
            var composite = new French15CompositeValidator(package).CheckInvoice(bytes, false, null, businessContext: context with { DeliveryDates = facts with { AllDeliveriesProvided = false, Deliveries = [new("L1", new DateOnly(2027, 9, 7))] } });
            check(both.Complete && both.Issues.Count == 0 && different.Issues.Any(i => i.Rule == "BR-FR-CO-17" && i.Severity == "error") &&
                !incomplete.Complete && incomplete.Issues.Any(i => i.Rule == "BR-FR-CO-17" && i.Severity == "error") && !wrongHash.Complete &&
                composite.Outcome == "rejected" && composite.Issues.Any(i => i.Rule == "BR-FR-CO-17" && i.Severity == "error"),
                "French multiple delivery dates are source-bound and preserve independently established mismatches");
        }
        var nativeCii = cii.Replace("<u:DateTimeString format=\"102\">20270910</u:DateTimeString>", "<u:DateTime>2027-09-10T00:00:00+14:00</u:DateTime>")
            .Replace("<u:DateTimeString format=\"102\">20270908</u:DateTimeString>", "<u:DateTime>2027-09-08T23:59:59Z</u:DateTime>")
            .Replace("<u:DateTimeString format=\"102\">20270909</u:DateTimeString>", "<u:DateTime>2027-09-09T00:00:00-12:00</u:DateTime>");
        var nativeBytes = Encoding.UTF8.GetBytes(nativeCii);
        var nativeFacts = new FrenchDeliveryDates15Evidence(Convert.ToHexString(SHA256.HashData(nativeBytes)), true,
            [new("L1", new DateOnly(2027, 9, 8)), new("L2", new DateOnly(2027, 9, 9))]);
        var nativeContext = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 10), "380", false, null, null, null, null, null, null, false, null, true, []) { DeliveryDates = nativeFacts };
        var nativeResult = FrenchDeliveryDate15.Check(nativeBytes, nativeContext);
        check(nativeResult.Complete && nativeResult.Issues.Count == 0, "CII native date-times bind their stated calendar dates to delivery evidence");
        var offsetXml = ubl.Replace("2027-09-10", "2027-09-10+14:00").Replace("2027-09-08", "2027-09-08+14:00").Replace("2027-09-09", "2027-09-09-12:00");
        var offsetBytes = Encoding.UTF8.GetBytes(offsetXml);
        var offsetFacts = new FrenchDeliveryDates15Evidence(Convert.ToHexString(SHA256.HashData(offsetBytes)), true,
            [new("L1", new DateOnly(2027, 9, 8)), new("L2", new DateOnly(2027, 9, 9))]);
        var offsetContext = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 10), "380", false, null, null, null, null, null, null, false, null, true, []) { DeliveryDates = offsetFacts };
        var offsetResult = FrenchDeliveryDate15.Check(offsetBytes, offsetContext);
        check(offsetResult.Complete && offsetResult.Issues.Count == 0, "UBL delivery comparisons preserve the dates written with XML timezone offsets");
        var periodXml = ubl.Replace("<cac:InvoiceLine>", "<cac:InvoicePeriod><cbc:StartDate>2027-09-01</cbc:StartDate><cbc:EndDate>2027-09-09</cbc:EndDate></cac:InvoicePeriod><cac:InvoiceLine>")
            .Replace("<cac:InvoicePeriod><cbc:StartDate>2027-09-01</cbc:StartDate><cbc:EndDate>2027-09-09</cbc:EndDate></cac:InvoicePeriod><cac:InvoiceLine><cbc:ID>L2", "<cac:InvoiceLine><cbc:ID>L2")
            .Replace("<cac:Delivery><cbc:ActualDeliveryDate>2027-09-08</cbc:ActualDeliveryDate></cac:Delivery>", "")
            .Replace("<cac:Delivery><cbc:ActualDeliveryDate>2027-09-09</cbc:ActualDeliveryDate></cac:Delivery>", "");
        var periodBytes = Encoding.UTF8.GetBytes(periodXml);
        var periodFacts = new FrenchDeliveryDates15Evidence(Convert.ToHexString(SHA256.HashData(periodBytes)), true,
            [new("L1", new DateOnly(2027, 9, 8)), new("L2", new DateOnly(2027, 9, 9))])
        { IsPeriodicInvoice = true, PeriodStart = new DateOnly(2027, 9, 1), PeriodEnd = new DateOnly(2027, 9, 9) };
        var periodContext = new FrenchBusinessContext15Evidence(new DateOnly(2027, 9, 10), "380", false, null, null, null, null, null, null, false, null, true, []) { DeliveryDates = periodFacts };
        var periodValid = FrenchDeliveryDate15.Check(periodBytes, periodContext);
        var periodUnknown = FrenchDeliveryDate15.Check(periodBytes, periodContext with { DeliveryDates = periodFacts with { IsPeriodicInvoice = null } });
        var periodConflict = FrenchDeliveryDate15.Check(periodBytes, periodContext with { DeliveryDates = periodFacts with { PeriodStart = new DateOnly(2027, 9, 2) } });
        check(periodValid.Complete && periodValid.Issues.Count == 0 && !periodUnknown.Complete && !periodUnknown.Issues.Any(i => i.Severity == "error") &&
            !periodConflict.Complete && !periodConflict.Issues.Any(i => i.Severity == "error"),
            "A matching authenticated periodic interval may represent multiple deliveries");
    }
}
