using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchDepositPaymentCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:InvoiceTypeCode>386</cbc:InvoiceTypeCode><cbc:IssueDate>2026-12-10</cbc:IssueDate><cbc:DueDate>2026-12-12</cbc:DueDate></Invoice>""";
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocument><a:TypeCode>500</a:TypeCode><a:IssueDateTime><u:DateTimeString format="102">20261210</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:SpecifiedTradePaymentTerms><a:DueDateDateTime><u:DateTimeString format="102">20261212</u:DateTimeString></a:DueDateDateTime></a:SpecifiedTradePaymentTerms></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        foreach (var input in new[] { ubl, cii })
        {
            var bytes = Encoding.UTF8.GetBytes(input);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var facts = new FrenchDepositPayment15Evidence(hash, true, new DateOnly(2026, 12, 12));
            var matching = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts);
            var mismatch = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts with { PaymentDate = new DateOnly(2026, 12, 13) });
            var wrongHash = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts with { InputSha256 = new string('0', 64) });
            var undetermined = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts with { IsDetermined = false, PaymentDate = null });
            var conflict = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts, false);
            var missingDate = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts with { PaymentDate = null });
            var sameDate = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes, facts with { PaymentDate = new DateOnly(2026, 12, 10) });
            var context = new FrenchBusinessContext15Evidence(new DateOnly(2026, 12, 10), null, false, null, null, null, null, null, false, true, false, false, []) { DepositPaymentEvidence = facts };
            var composite = new French15CompositeValidator(package).CheckInvoice(bytes, false, null, businessContext: context);
            check(matching.Complete && matching.Issues.Count == 0 && mismatch.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") &&
                !wrongHash.Complete && !wrongHash.Issues.Any(i => i.Severity == "error") && undetermined.Complete &&
                !conflict.Complete && !conflict.Issues.Any(i => i.Severity == "error") && !missingDate.Complete && sameDate.Complete &&
                !composite.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error"),
                "Advance-payment facts bind the invoice and conflicting legacy evidence remains incomplete");
        }
        foreach (var type in new[] { "386", "500", "503" })
        {
            var invoice = ubl.Replace(">386<", ">" + type + "<");
            if (type == "503") invoice = invoice.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>")
                .Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2").Replace("InvoiceTypeCode", "CreditNoteTypeCode")
                .Replace("<cbc:DueDate>2026-12-12</cbc:DueDate>", "<cac:PaymentMeans xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cbc:PaymentDueDate>2026-12-12</cbc:PaymentDueDate></cac:PaymentMeans>");
            var bytes = Encoding.UTF8.GetBytes(invoice);
            var result = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(bytes,
                new(Convert.ToHexString(SHA256.HashData(bytes)), true, new DateOnly(2026, 12, 12)));
            check(result.Complete && result.Issues.Count == 0, "All three advance document types use their mapped UBL due date");
        }
        var missing = Encoding.UTF8.GetBytes(ubl.Replace("<cbc:DueDate>2026-12-12</cbc:DueDate>", ""));
        var missingFacts = new FrenchDepositPayment15Evidence(Convert.ToHexString(SHA256.HashData(missing)), true, new DateOnly(2026, 12, 12));
        var missingResult = FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(missing, missingFacts);
        var conflictingContext = new FrenchBusinessContext15Evidence(new DateOnly(2026, 12, 10), null, false, null, null, null, null, null, true, false, false, false, [])
        { DepositPaymentEvidence = missingFacts with { PaymentDate = new DateOnly(2026, 12, 10) } };
        var conflictingComposite = new French15CompositeValidator(package).CheckInvoice(missing, false, null, businessContext: conflictingContext);
        check(missingResult.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error") &&
            !conflictingComposite.Issues.Any(i => i.Rule == "BR-FR-CO-06" && i.Severity == "error"),
            "Missing deposit dates are rejected only when authenticated facts consistently establish the trigger");
    }
}
