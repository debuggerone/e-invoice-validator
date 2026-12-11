using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchPaidPaymentCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ProfileID>B2</cbc:ProfileID><cbc:DueDate>2026-12-10</cbc:DueDate><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>120.00</cbc:TaxInclusiveAmount><cbc:PrepaidAmount>120.00</cbc:PrepaidAmount><cbc:PayableAmount>0.00</cbc:PayableAmount></cac:LegalMonetaryTotal></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>B2</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString format="102">20261210</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:GrandTotalAmount>120.00</a:GrandTotalAmount><a:TotalPrepaidAmount>120.00</a:TotalPrepaidAmount><a:DuePayableAmount>0.00</a:DuePayableAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        foreach (var template in new[] { ubl, cii })
        foreach (var process in new[] { "B2", "S2", "M2" })
        {
            var input = template.Replace(">B2<", ">" + process + "<");
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var facts = new FrenchPaidPayment15Evidence(hash, new DateOnly(2026, 12, 10));
            var matching = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(bytes, facts);
            var wrongDate = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(bytes, facts with { PaymentDate = new DateOnly(2026, 12, 11) });
            var badHash = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(bytes, facts with { InputSha256 = new string('0', 64) });
            var conflict = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(bytes, facts, new DateOnly(2026, 12, 11));
            var missing = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(bytes, facts with { PaymentDate = null });
            check(matching.Complete && matching.Issues.Count == 0 && wrongDate.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") &&
                !badHash.Complete && !badHash.Issues.Any(i => i.Severity == "error") && !conflict.Complete && !conflict.Issues.Any(i => i.Severity == "error") && !missing.Complete,
                "Already-paid process binds payment date to the exact source for UBL and CII");
            var nonzero = Encoding.UTF8.GetBytes(input.Replace(">0.00</cbc:PayableAmount>", ">1.00</cbc:PayableAmount>").Replace(">0.00</a:DuePayableAmount>", ">1.00</a:DuePayableAmount>"));
            var independent = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(nonzero, facts);
            var context = new FrenchBusinessContext15Evidence(new DateOnly(2026, 12, 10), null, false, null, null, null, null, null, null, true, false, false, []) { PaidPaymentEvidence = facts };
            var composite = new French15CompositeValidator(package).CheckInvoice(nonzero, false, null, businessContext: context);
            var businessContext = FrenchBusinessContext15.Check(nonzero, context);
            check(!independent.Complete && independent.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") &&
                composite.Outcome == "rejected" && composite.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") &&
                businessContext.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error"),
                "Known nonzero payable survives mismatched payment evidence");
        }
        var creditXml = ubl.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>")
            .Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2")
            .Replace("<cbc:DueDate>2026-12-10</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-10</cbc:PaymentDueDate></cac:PaymentMeans>");
        var creditBytes = Encoding.UTF8.GetBytes(creditXml);
        var creditResult = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(creditBytes,
            new(Convert.ToHexString(SHA256.HashData(creditBytes)), new DateOnly(2026, 12, 10)));
        check(creditResult.Complete && creditResult.Issues.Count == 0, "Already-paid UBL credit notes use their mapped payment due date");
        var duplicate = Encoding.UTF8.GetBytes(cii.Replace("</a:DueDateDateTime>", "</a:DueDateDateTime><a:DueDateDateTime/>"));
        var duplicateResult = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(duplicate,
            new(Convert.ToHexString(SHA256.HashData(duplicate)), new DateOnly(2026, 12, 10)));
        var duplicateContext = Encoding.UTF8.GetBytes(cii.Replace("</r:ExchangedDocumentContext>", "</r:ExchangedDocumentContext><r:ExchangedDocumentContext/>"));
        var duplicateContextResult = FrenchInvoice15PaidProcessSupplement.CheckWithEvidence(duplicateContext,
            new(Convert.ToHexString(SHA256.HashData(duplicateContext)), new DateOnly(2026, 12, 10)));
        check(!duplicateResult.Complete && !duplicateContextResult.Complete,
            "Already-paid CII checks reject duplicate due-date and context wrappers");
    }
}
