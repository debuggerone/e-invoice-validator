using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;
using static CliOutput;
using static CliFiles;
using static FrenchPackage;
using static CdarInputs;
using static InvoiceInputs;
using static ReportingInputs;

internal static class CdarCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length >= 4 && args[0] == "france-1.5-cdar" &&
            (args[3] is "--public-platform" or "--other-recipient"))
        {
            string? file = null, sbdh = null, sellerId = null, sellerIdsPath = null, invoiceDatesPath = null, codeListPath = null, codeListHash = null, periodsPath = null, publicKeyPath = null, signaturePath = null, manifestHash = null, schemaPath = null, schemaHash = null, reasonEvidencePath = null, transportPath = null, invoiceEvidencePath = null, parisTimePath = null, referencePath = null, platformPath = null, statusTimePath = null, transitionEvidencePath = null, transitionPolicyPath = null;
            DateOnly? schemaDate = null;
            bool? rejectedAtEmission = null, isB2g = null, timestampIsCet = null, emittedByPublicPlatform = null;
            FrenchStatusSubject? statusSubject = null;
            var largeInput = false;
            foreach (var option in args.Skip(4))
            {
                if (option.StartsWith("--file=", StringComparison.Ordinal) && file is null) file = option[7..];
                else if (option == "--large-input" && !largeInput) largeInput = true;
                else if (option.StartsWith("--sbdh=", StringComparison.Ordinal) && sbdh is null) sbdh = option[7..];
                else if (option.StartsWith("--transport-evidence=", StringComparison.Ordinal) && transportPath is null && option.Length > "--transport-evidence=".Length) transportPath = option["--transport-evidence=".Length..];
                else if (option.StartsWith("--seller-id=", StringComparison.Ordinal) && sellerId is null) sellerId = option[12..];
                else if (option.StartsWith("--seller-ids=", StringComparison.Ordinal) && sellerIdsPath is null) sellerIdsPath = option[13..];
                else if (option.StartsWith("--invoice-dates=", StringComparison.Ordinal) && invoiceDatesPath is null) invoiceDatesPath = option[16..];
                else if (option.StartsWith("--invoice-evidence=", StringComparison.Ordinal) && invoiceEvidencePath is null && option.Length > "--invoice-evidence=".Length) invoiceEvidencePath = option["--invoice-evidence=".Length..];
                else if (option.StartsWith("--paris-timestamps=", StringComparison.Ordinal) && parisTimePath is null && option.Length > "--paris-timestamps=".Length) parisTimePath = option["--paris-timestamps=".Length..];
                else if (option.StartsWith("--status-time-context=", StringComparison.Ordinal) && statusTimePath is null && option.Length > "--status-time-context=".Length) statusTimePath = option["--status-time-context=".Length..];
                else if (option.StartsWith("--transition-evidence=", StringComparison.Ordinal) && transitionEvidencePath is null && option.Length > "--transition-evidence=".Length) transitionEvidencePath = option["--transition-evidence=".Length..];
                else if (option.StartsWith("--transition-policy=", StringComparison.Ordinal) && transitionPolicyPath is null && option.Length > "--transition-policy=".Length) transitionPolicyPath = option["--transition-policy=".Length..];
                else if (option.StartsWith("--reporting-periods=", StringComparison.Ordinal) && periodsPath is null) periodsPath = option[20..];
                else if (option.StartsWith("--reason-evidence=", StringComparison.Ordinal) && reasonEvidencePath is null && option.Length > 18) reasonEvidencePath = option[18..];
                else if (option.StartsWith("--reference-context=", StringComparison.Ordinal) && referencePath is null && option.Length > "--reference-context=".Length) referencePath = option["--reference-context=".Length..];
                else if (option.StartsWith("--platform-context=", StringComparison.Ordinal) && platformPath is null && option.Length > "--platform-context=".Length) platformPath = option["--platform-context=".Length..];
                else if (option.StartsWith("--status-subject=", StringComparison.Ordinal) && statusSubject is null)
                {
                    statusSubject = option[17..] switch
                    {
                        "invoice" => FrenchStatusSubject.Invoice,
                        "mandatory-invoice-data" => FrenchStatusSubject.MandatoryInvoiceData,
                        "reporting-in" => FrenchStatusSubject.EReportingIn,
                        "reporting-re" => FrenchStatusSubject.EReportingRe,
                        "directory" => FrenchStatusSubject.DirectoryData,
                        "lifecycle" => FrenchStatusSubject.LifecycleMessage,
                        "transport" => FrenchStatusSubject.TransportFlow,
                        _ => null
                    };
                    if (statusSubject is null) return Usage();
                }
                else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
                else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
                else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
                else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
                else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                         DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
                else if (option.StartsWith("--public-key=", StringComparison.Ordinal) && publicKeyPath is null) publicKeyPath = option["--public-key=".Length..];
                else if (option.StartsWith("--signature=", StringComparison.Ordinal) && signaturePath is null) signaturePath = option["--signature=".Length..];
                else if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && manifestHash is null && option.Length > "--manifest-sha256=".Length) manifestHash = option["--manifest-sha256=".Length..];
                else if (option is "--status-time-cet" or "--status-time-not-cet")
                {
                    if (timestampIsCet is not null) return Usage();
                    timestampIsCet = option == "--status-time-cet";
                }
                else if (option is "--b2g" or "--not-b2g")
                {
                    if (isB2g is not null) return Usage();
                    isB2g = option == "--b2g";
                }
                else if (option is "--rejected-emission" or "--rejected-reception")
                {
                    if (rejectedAtEmission is not null) return Usage();
                    rejectedAtEmission = option == "--rejected-emission";
                }
                else if (option is "--timestamp-cet" or "--timestamp-not-cet")
                {
                    if (timestampIsCet is not null) return Usage();
                    timestampIsCet = option == "--timestamp-cet";
                }
                else if (option is "--sender-public-platform" or "--sender-not-public-platform")
                {
                    if (emittedByPublicPlatform is not null) return Usage();
                    emittedByPublicPlatform = option == "--sender-public-platform";
                }
                else return Usage();
            }
            if ((transitionEvidencePath is null) != (transitionPolicyPath is null) || (codeListPath is null) != (codeListHash is null) || (publicKeyPath is null) != (signaturePath is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (rejectedAtEmission is not null && codeListPath is null) || (sellerId is not null && sellerIdsPath is not null) || (transportPath is not null && (file is not null || sbdh is not null)) || (invoiceEvidencePath is not null && (invoiceDatesPath is not null || sellerId is not null || sellerIdsPath is not null)) || ((referencePath is not null || platformPath is not null) && statusSubject is null)) return Usage();
            var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
            var limits = largeInput ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
            var validator = new French15CompositeValidator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash), null, limits);
            var periods = periodsPath is null ? null : ReadReportingPeriods(periodsPath);
            var xml = ReadInput(args[2], limits.MaxBytes);
            var dates = invoiceDatesPath is null ? null : ReadInvoiceDates(invoiceDatesPath);
            var sellers = sellerIdsPath is null ? null : ReadGroupGross(sellerIdsPath, "Invoice seller");
            var transportEvidence = transportPath is null ? null : ReadCdarTransportEvidence(transportPath);
            var invoiceEvidence = invoiceEvidencePath is null ? null : ReadCdarInvoiceEvidence(invoiceEvidencePath);
            var parisEvidence = parisTimePath is null ? null : ReadCdarParisEvidence(parisTimePath);
            var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
            if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
            var reasonEvidence = reasonEvidencePath is null ? null : ReadCdarReasonEvidence(reasonEvidencePath);
            var referenceContext = referencePath is null ? null : ReadCdarReferenceContext(referencePath);
            var platformContext = platformPath is null ? null : ReadCdarPlatformContext(platformPath);
            var statusTime = statusTimePath is null ? null : ReadFrenchExternalEvidence<FrenchCdarStatusTime15Evidence>(statusTimePath);
            var result = schema is null
                ? validator.CheckCdarWithStatusTime(xml, args[3] == "--public-platform", referenceContext, platformContext, statusTime, reasonEvidence, timestampIsCet, file, sbdh, sellerId, codeLists, rejectedAtEmission, dates, sellers, periods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisEvidence)
                : validator.CheckCdarWithSchemaAndStatusTime(xml, args[3] == "--public-platform", schema, referenceContext, platformContext, statusTime, reasonEvidence, timestampIsCet, file, sbdh, sellerId, codeLists, rejectedAtEmission, dates, sellers, periods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisEvidence);
            if (transitionEvidencePath is not null)
            {
                var transitionEvidence = JsonSerializer.Deserialize<FrenchCdarTransitionEvidence15>(ReadCdarContextJson(transitionEvidencePath), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing CDAR transition evidence.");
                var transitionPolicy = JsonSerializer.Deserialize<FrenchCdarTransitionPolicy15>(ReadCdarContextJson(transitionPolicyPath!), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing CDAR transition policy.");
                result = FrenchCdar15Transitions.Apply(result, xml, statusSubject, transitionEvidence, transitionPolicy, limits);
            }
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        if (args.Length == 3 && args[0] == "france-cdar-1.5-check" && (args[2] is "--public-platform" or "--other-recipient"))
        {
            var result = FrenchCdar15Supplement.Check(ReadInput(args[1]), args[2] == "--public-platform");
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
            return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
        }
        return null;
    }
}
