using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchReportingSignedZeroCases
{
    internal static void Run(Action<bool, string> check)
    {
        static FrenchReporting15Result Assess(string price, string gross, string quantity = "1") =>
            FrenchTransactionReporting15Validator.CheckNumbers(Encoding.UTF8.GetBytes(
                "<Report><TransactionsReport><Invoice><Line><BilledQuantity>" + quantity +
                "</BilledQuantity><Price><PriceAmount>" + price + "</PriceAmount><AllowanceChargeBaseAmount>" + gross +
                "</AllowanceChargeBaseAmount></Price></Line></Invoice></TransactionsReport></Report>"));

        var signedZero = Assess("-0.000000", "-0");
        var negative = Assess("-0.000001", "0");
        var independentError = Assess("-0.000001", "0", "1.00000");
        check(signedZero.Complete && signedZero.Issues.Count == 0,
            "A signed zero unit price has the numeric value zero");
        check(!negative.Complete && negative.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "information") &&
            !negative.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "error"),
            "A negative unit price retains the unresolved source conflict");
        check(!independentError.Complete && independentError.Issues.Any(i => i.Rule == "FR-PPF-G1-15" && i.Severity == "error"),
            "An uncertain negative price does not hide an independent quantity violation");
        var atLimit = Assess("1234567890123.123456", "0");
        var overLimit = Assess("12345678901234.123456", "-0.000001");
        var overScale = Assess("1.0000001", "-0.000001");
        check(atLimit.Complete && atLimit.Issues.Count == 0 && !overLimit.Complete &&
            overLimit.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "error") &&
            overLimit.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "information") &&
            !overScale.Complete && overScale.Issues.Any(i => i.Rule == "FR-PPF-G1-16" && i.Severity == "error"),
            "Price precision violations remain independent of an unresolved negative gross price");
    }
}
