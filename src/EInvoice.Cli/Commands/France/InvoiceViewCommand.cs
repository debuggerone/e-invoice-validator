using System.Text.Json;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static CdarInputs;
using static InvoiceInputs;

internal static class InvoiceViewCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "france-invoice-1.5-amounts")
        {
            var result = FrenchInvoice15AmountSupplement.Check(ReadInput(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "mapped-en16931-amounts-only", result.Complete, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        if ((args.Length is >= 2 and <= 4) && args[0] == "france-bidirectional-1.5-view")
        {
            string? grossPath = null;
            var large = false;
            foreach (var option in args.Skip(2))
            {
                if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && grossPath is null) grossPath = option[14..];
                else if (option == "--large-input" && !large) large = true;
                else return Usage();
            }
            var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var xml = ReadInput(args[1], limits.MaxBytes);
            var (selfBilled, inverse) = grossPath is null
                ? FrenchBidirectional15CiiReader.Read(xml, limits)
                : FrenchBidirectional15UblReader.Read(xml, ReadGroupGross(grossPath), limits);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", SelfBilled = selfBilled, Inverse = inverse }));
            return 0;
        }
        if ((args.Length is >= 2 and <= 4) && args[0] == "france-multiseller-1.5-view")
        {
            string? grossPath = null;
            var large = false;
            foreach (var option in args.Skip(2))
            {
                if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && grossPath is null) grossPath = option[14..];
                else if (option == "--large-input" && !large) large = true;
                else return Usage();
            }
            var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var xml = ReadInput(args[1], limits.MaxBytes);
            var views = grossPath is null
                ? FrenchBidirectional15CiiReader.ReadMultiSeller(xml, limits)
                : FrenchBidirectional15UblReader.ReadMultiSeller(xml, ReadGroupGross(grossPath), limits);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", Views = views }));
            return 0;
        }
        if ((args.Length is 2 or 3) && args[0] == "france-invoice-1.5-correction")
        {
            if (args.Length == 3 && (!args[2].StartsWith("--evidence=", StringComparison.Ordinal) || args[2].Length == "--evidence=".Length)) return Usage();
            var input = ReadInput(args[1]);
            var evidence = args.Length == 3 ? ReadCorrectionEvidence(args[2]["--evidence=".Length..]) : null;
            var result = FrenchCorrection15Supplement.Check(input, evidence);
            var hasAmountEvidence = evidence is not null && (evidence.AmountEvidence is not null || evidence.AdditionalAmountEvidence is null || evidence.AdditionalAmountEvidence.Count > 0);
            var amounts = hasAmountEvidence ? FrenchCorrection15Supplement.CheckAmountEvidence(input, evidence!) : null;
            var issues = result.Issues.Concat(amounts?.Issues ?? []).ToArray();
            var complete = result.Complete && (amounts?.Complete ?? true);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-correction-cases", Complete = complete, Issues = issues }));
            return issues.Any(i => i.Severity == "error") ? 2 : !complete ? 3 : 0;
        }
        if (args.Length == 2 && (args[0] is "france-invoice-1.5-identity" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-cardinality" or "france-invoice-1.5-payable" or "france-invoice-1.5-extended-totals" or "france-invoice-1.5-group-totals" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure"))
        {
            var xml = ReadInput(args[1]);
            var result = args[0] switch
            {
                "france-invoice-1.5-identity" => FrenchInvoice15IdentitySupplement.Check(xml),
                "france-invoice-1.5-dates" => FrenchInvoice15DateSupplement.Check(xml),
                "france-invoice-1.5-text-limits" => FrenchInvoice15TextLimits.Check(xml),
                "france-invoice-1.5-cardinality" => FrenchInvoice15CardinalitySupplement.Check(xml),
                "france-invoice-1.5-payable" => FrenchInvoice15PayableSupplement.Check(xml),
                "france-invoice-1.5-extended-totals" => FrenchExtendedLineTotals15Supplement.Check(xml),
                "france-invoice-1.5-group-totals" => FrenchExtendedGroupTotals15Supplement.Check(xml),
                "france-invoice-1.5-credit-reference" => FrenchInvoice15CreditReference.Check(xml),
                "france-invoice-1.5-group-structure" => FrenchMultiSeller15Structure.Check(xml),
                _ => FrenchInvoice15NotesSupplement.Check(xml)
            };
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-rules-only", result.Complete, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        if ((args.Length is 2 or 3) && args[0] == "france-multiseller-1.5-check")
        {
            if (args.Length == 3 && !args[2].StartsWith("--group-gross=", StringComparison.Ordinal)) return Usage();
            var result = FrenchMultiSeller15Supplement.Check(ReadInput(args[1]), args.Length == 3 ? ReadGroupGross(args[2][14..]) : null);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-multiseller-rules-only", result.Complete, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        if ((args.Length is 3 or 4) && args[0] == "france-invoice-1.5-check" &&
            (args[2] is "--b2c-international" or "--other-processing") &&
            (args.Length == 3 || (args[3] is "--seller-listed" or "--seller-not-listed")))
        {
            var xml = ReadInput(args[1]);
            var amount = FrenchInvoice15AmountSupplement.Check(xml);
            var business = FrenchInvoice15BusinessSupplement.Check(xml);
            var vat = FrenchVatRate15Supplement.Check(xml, args[2] == "--b2c-international");
            bool? listed = args.Length == 3 ? null : args[3] == "--seller-listed";
            var singleTaxable = FrenchSingleTaxableEntity15Supplement.Check(xml, listed);
            var complete = amount.Complete && business.Complete && vat.Complete && singleTaxable.Complete;
            var issues = amount.Issues.Concat(business.Issues).Concat(vat.Issues).Concat(singleTaxable.Issues).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", Complete = complete, Issues = issues }));
            return !complete ? 3 : issues.Length > 0 ? 2 : 0;
        }
        if (args.Length >= 3 && args[0] == "france-chorus-pro-1.5-check" &&
            (args[2] is "--directory-listed" or "--directory-not-listed" or "--directory-unknown"))
        {
            bool? listed = args[2] switch { "--directory-listed" => true, "--directory-not-listed" => false, _ => null };
            string? buyerSiren = null;
            FrenchChorusDirectoryEvidence? directoryEvidence = null;
            var large = false;
            foreach (var option in args.Skip(3))
            {
                if (option == "--large-input" && !large) large = true;
                else if (option.StartsWith("--buyer-siren=", StringComparison.Ordinal) && buyerSiren is null)
                    buyerSiren = option["--buyer-siren=".Length..];
                else if (option.StartsWith("--directory-evidence=", StringComparison.Ordinal) && directoryEvidence is null)
                    directoryEvidence = JsonSerializer.Deserialize<FrenchChorusDirectoryEvidence>(
                        ReadCdarContextJson(option["--directory-evidence=".Length..]), CdarContextOptions())
                        ?? throw new InvalidDataException("Missing Chorus directory evidence.");
                else return Usage();
            }
            var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var result = FrenchChorusPro15Supplement.Check(ReadInput(args[1], limits.MaxBytes), listed, buyerSiren, directoryEvidence, limits);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
            return result.Issues.Any(i => i.Severity == "error" && i.Rule == "BR-FR-CPRO-19") ? 2 :
                !result.Complete ? 3 : result.Issues.Any(i => i.Severity == "error") ? 2 : 0;
        }
        return null;
    }
}
