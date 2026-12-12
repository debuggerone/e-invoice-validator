using System.Text;
using EInvoice.SDK.France;

// Invoke Run from the integrated smoke harness after merging this isolated slice.
internal static class FrenchPaymentReporting15Tests
{
    internal static void Run()
    {
        var control = new DateOnly(2026, 12, 1);
        static byte[] Xml(string invoiceDate = "20261101", string paymentDate = "20261102", string rate = "20.00", string currency = "EUR", string amount = "123.456789", string extra = "") =>
            Encoding.UTF8.GetBytes($"<Report>{extra}<PaymentsReport><Invoice><InvoiceID>INV-1</InvoiceID><IssueDate>{invoiceDate}</IssueDate><Payment><Date>{paymentDate}</Date><SubTotals><TaxPercent>{rate}</TaxPercent><CurrencyCode>{currency}</CurrencyCode><Amount>{amount}</Amount></SubTotals></Payment></Invoice></PaymentsReport></Report>");
        var noCurrency = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Xml()).Replace("<CurrencyCode>EUR</CurrencyCode>", ""));
        var identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(noCurrency));
        var euroEvidence = new FrenchReportingTaxCurrencyEvidence(identity, new Dictionary<int, string> { [0] = "EUR" });
        var dollarEvidence = new FrenchReportingTaxCurrencyEvidence(identity, new Dictionary<int, string> { [0] = "USD" });
        Assert(FrenchPaymentReporting15Validator.Check(noCurrency, control, euroEvidence).Complete);
        Assert(Has(FrenchPaymentReporting15Validator.Check(noCurrency, control, dollarEvidence), "FR-PPF-G6-27"));
        Assert(!FrenchPaymentReporting15Validator.Check(noCurrency, control, euroEvidence with { InputSha256 = new string('0', 64) }).Complete);
        static void Assert(bool condition) { if (!condition) throw new Exception("Payment reporting assertion failed."); }
        static bool Has(FrenchReporting15Result result, string rule) => result.Issues.Any(i => i.Rule == rule);
        var valid = FrenchPaymentReporting15Validator.Check(Xml(), control);
        Assert(valid.Complete && valid.Issues.Count == 0);
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(paymentDate: "20261202"), control), "FR-PPF-G1-07"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(invoiceDate: "20260230"), control), "FR-PPF-G1-09"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(invoiceDate: "19991231"), control), "FR-PPF-G1-36"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(rate: "6"), control), "FR-PPF-G1-24"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(currency: "USD"), control), "FR-PPF-G6-27"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Xml()).Replace("INV-1", " invalid ")), control), "FR-PPF-G1-05"));
        var transactionPayment = Encoding.UTF8.GetBytes("<Report><PaymentsReport><Transactions><Payment><Date>20261102</Date><SubTotals><TaxPercent>20</TaxPercent><CurrencyCode>EUR</CurrencyCode><Amount>10</Amount></SubTotals></Payment></Transactions></PaymentsReport></Report>");
        Assert(FrenchPaymentReporting15Validator.Check(transactionPayment, control) is { Complete: true, Issues.Count: 0 });
        var partial = Encoding.UTF8.GetString(Xml(currency: "USD")).Replace("</PaymentsReport>", "<Invoice><Payment/></Invoice></PaymentsReport>");
        var partialResult = FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes(partial), control);
        Assert(!partialResult.Complete && Has(partialResult, "FR-PPF-G6-27"));
        Assert(!FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Xml()).Replace("<CurrencyCode>EUR</CurrencyCode>", "")), control).Complete);
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(rate: "20.0000"), control), "FR-PPF-G1-24"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(amount: "1.1234567"), control), "FR-PPF-G7-07"));
        Assert(Has(FrenchPaymentReporting15Validator.Check(Xml(amount: "12345678901234567890"), control), "FR-PPF-G7-07"));
        var combined = Encoding.UTF8.GetBytes("<Report><TransactionsReport><Transactions/></TransactionsReport><PaymentsReport><Transactions><Payment><Date>20261102</Date><SubTotals><TaxPercent>20</TaxPercent><CurrencyCode>EUR</CurrencyCode><Amount>1</Amount></SubTotals></Payment></Transactions></PaymentsReport></Report>");
        Assert(Has(FrenchPaymentReporting15Validator.Check(combined, control), "FR-PPF-G6-29"));
        var ambiguous = FrenchPaymentReporting15Validator.Check(Xml(extra: "<TransactionsReport/><PaymentsReport/>"), control);
        Assert(!ambiguous.Complete && Has(ambiguous, "FR-PPF-G6-29"));
        var transactionsOnly = FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes("<Report><TransactionsReport/></Report>"), control);
        Assert(!transactionsOnly.Complete && !Has(transactionsOnly, "FR-PPF-G6-29"));
        Assert(!FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes("<Report><PaymentsReport><Invoice><Payment/></Invoice></PaymentsReport></Report>"), control).Complete);
        Assert(!FrenchPaymentReporting15Validator.Check(Encoding.UTF8.GetBytes("<!DOCTYPE Report [<!ENTITY x 'x'>]><Report/>"), control).Complete);
    }
}
