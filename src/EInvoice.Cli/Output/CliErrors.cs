using System.Security.Cryptography;
using System.Text.Json;
using static CliOutput;

internal static class CliErrors
{
    private static bool UsesStandardError(string[] args) =>
        args.Length > 0 && (args[0] is "issue-xml" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or
            "issue-xml-batch" or "compare-pdf" or "extract-pdf" or "render-html" or "provision-offline" or
            "offline" or "doctor");

    private static bool UsesStandardOutput(string[] args) =>
        args.Length > 0 && (args[0] is "france-1.4-invoice" or "france-cdar-1.4" or "validate" or "validate-signed" or
            "compare-rules" or "compare-portfolio" or "france-cdar-1.5-check" or
            "france-cdar-reporting-periods" or "france-reporting-1.5-check" or
            "france-reporting-1.4-transmission-check" or "france-reporting-1.4-package" or
            "france-transaction-reporting-1.5-check" or "france-transaction-reporting-1.5-composite" or
            "france-payment-reporting-1.5-check" or "france-payment-reporting-1.5-composite" or
            "france-bidirectional-1.5-view" or "france-multiseller-1.5-view" or "france-invoice-1.5-amounts"
            or "france-invoice-1.5-identity" or "france-invoice-1.5-identity-key" or
            "france-invoice-1.5-extensions" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or
            "france-invoice-1.5-text-limits" or "france-invoice-1.5-cardinality" or
            "france-invoice-1.5-payable" or "france-invoice-1.5-extended-totals" or
            "france-invoice-1.5-group-totals" or "france-invoice-1.5-credit-reference" or
            "france-invoice-1.5-correction" or "france-invoice-1.5-group-structure" or
            "france-invoice-1.5-check" or "france-multiseller-1.5-check" or "france-chorus-pro-1.5-check" or
            "france-1.5-invoice" or "france-1.5-cdar" or "france-schema-check" or "france-codelist-check" or
            "france-invoice-to-report-1.5" or "france-grouped-invoice-to-report-1.5");

    private static bool IsReportingFailure(string[] args, Exception ex) =>
        args.Length > 0 && args[0] == "france-reporting-1.5-create" && ex is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or CryptographicException or
            JsonException or System.Xml.XmlException or System.Xml.Schema.XmlSchemaException or
            InvalidOperationException or OverflowException;

    internal static bool Handles(string[] args, Exception ex) =>
        ex is CliOfflineUsageException or EInvoice.SDK.Persistence.IdempotencyConflictException ||
        IsReportingFailure(args, ex) ||
        ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is
            ArgumentException || ex is CryptographicException || ex is JsonException || ex is
            System.Xml.XmlException || ex is System.Xml.Schema.XmlSchemaException || (UsesStandardError(args)
            && (ex is InvalidOperationException or OverflowException or NullReferenceException or
            OperationCanceledException));

    internal static int Report(string[] args, Exception ex)
    {
        if (ex is CliOfflineUsageException)
            return IsIssuanceCommand(args) ? IssuanceUsage() : Usage();
        if (ex is EInvoice.SDK.Persistence.IdempotencyConflictException && !IsReportingFailure(args, ex))
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "rejected", error = "idempotency-conflict" }));
            return 2;
        }
        if (UsesStandardError(args))
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name, message = ex.Message }));
            return 3;
        }
        var structured = IsReportingFailure(args, ex) || UsesStandardOutput(args);
        if (structured) Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
        Console.Error.WriteLine(ex.Message);
        return structured ? 3 : 2;
    }
}
