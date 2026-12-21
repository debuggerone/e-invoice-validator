using System.Text.Json;
using System.Security.Cryptography;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;

internal static class ValidationCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length == 6 && args[0] == "validate-signed")
        {
            using var key = RSA.Create();
            var pem = File.ReadAllText(args[4]);
            if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
                throw new InvalidDataException("Expected a public key PEM.");
            key.ImportFromPem(pem);
            var sdk = EInvoiceSdk.FromSignedRulePackage(args[1], key, File.ReadAllBytes(args[5]));
            var invoice = ReadInput(args[3]);
            var result = sdk.Validate(invoice, args[2]);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                result.Complete,
                result.IsValid,
                outcome = Outcome(result),
                result.Issues,
                guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null)
            }, new JsonSerializerOptions { WriteIndented = true }));
            return ValidationExit(result);
        }

        if (args.Length >= 4 && args[0] == "validate")
        {
            var large = false;
            bool explainAmounts = false;
            string? language = null;
            string? trustedHash = null;
            foreach (var option in args.Skip(4))
            {
                if (option == "--explain-amounts" && !explainAmounts) explainAmounts = true;
                else if (language is null && option is "--language=de" or "--language=en") language = option[11..];
                else if (option == "--large-input" && !large) large = true;
                else if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && trustedHash is null && option.Length > "--manifest-sha256=".Length)
                    trustedHash = option["--manifest-sha256=".Length..];
                else return Usage();
            }
            var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var registry = trustedHash is null ? PortableRulePackage.Load(args[1]) : PortableRulePackage.LoadWithTrustedManifestHash(args[1], trustedHash).Registry;
            var sdk = new EInvoiceSdk(registry, new Validator(new SaxonSchematron(40_000_000, limits), null, limits));
            var invoice = ReadInput(args[3], limits.MaxBytes);
            var result = sdk.Validate(invoice, args[2]);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                result.Complete,
                result.IsValid,
                outcome = Outcome(result),
                result.Issues,
                guidance = DiagnosticGuidance.Report(result, language ?? "en"),
                calculations = explainAmounts ? InvoiceXml.ExplainCalculations(invoice, result) : null
            }, new JsonSerializerOptions { WriteIndented = true }));
            return ValidationExit(result);
        }
        return null;
    }
}
