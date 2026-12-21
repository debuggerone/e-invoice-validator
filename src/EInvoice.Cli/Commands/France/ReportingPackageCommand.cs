using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliOutput;
using static CliFiles;
using static InvoiceInputs;
using static ReportingInputs;
using static ReportingPartyInputs;
using static ReportingTaxInputs;

internal static class ReportingPackageCommand
{
    internal static async Task<int?> Run(string[] args)
    {
        if (args.Length > 0 && args[0] == "france-reporting-1.5-create")
        {
            if (args.Length is < 4 or > 7 || args[1] is not ("10.1" or "10.2" or "10.3" or "10.4")) return Usage();
            string? schemaPath = null, schemaHash = null;
            DateOnly? schemaDate = null;
            foreach (var option in args.Skip(4))
            {
                if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
                else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
                else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                    DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) schemaDate = date;
                else return Usage();
            }
            if ((schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null)) return Usage();
            var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
            if (schemaDate is DateOnly assessmentDate) schema = schema!.WithAssessmentDate(assessmentDate);
            var document = CliFrenchReporting.Create(args[1], ReadInput(args[2]), schema);
            await WriteOutputAsync(args[3], document.Xml, privateFile: true, overwrite: false);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = $"selected-flow-{args[1]}", document.OutputSha256,
                document.SelectedSchemaChecked, document.SchemaDescriptorSha256, document.FullCoverageEstablished }));
            return 0;
        }
        if (args.Length is >= 3 and <= 24 && args[0] == "france-reporting-1.4-package")
        {
            string? currencyPath = null, taxCurrencyPath = null, invoiceContextPath = null, vatOptionPath = null, declarantPath = null, registrationPath = null, invoiceHistoryPath = null, transmissionHistoryPath = null, codeListPath = null, codeListHash = null, ecoNotePath = null, legalFieldsPath = null, deliveryPath = null, deliveryTimingPath = null, timeBasisPath = null, creationPath = null, foreignPath = null, marginPath = null, numberingPath = null, businessPath = null;
            DateOnly? controlDate = null;
            foreach (var option in args.Skip(3))
            {
                if (option.StartsWith("--payment-currencies=", StringComparison.Ordinal) && currencyPath is null && option.Length > "--payment-currencies=".Length)
                    currencyPath = option["--payment-currencies=".Length..];
                else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > "--tax-currencies=".Length)
                    taxCurrencyPath = option["--tax-currencies=".Length..];
                else if (option.StartsWith("--invoice-context=", StringComparison.Ordinal) && invoiceContextPath is null && option.Length > "--invoice-context=".Length)
                    invoiceContextPath = option["--invoice-context=".Length..];
                else if (option.StartsWith("--vat-options=", StringComparison.Ordinal) && vatOptionPath is null && option.Length > "--vat-options=".Length)
                    vatOptionPath = option["--vat-options=".Length..];
                else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > "--declarant-context=".Length)
                    declarantPath = option["--declarant-context=".Length..];
                else if (option.StartsWith("--registration-context=", StringComparison.Ordinal) && registrationPath is null && option.Length > "--registration-context=".Length)
                    registrationPath = option["--registration-context=".Length..];
                else if (option.StartsWith("--invoice-history=", StringComparison.Ordinal) && invoiceHistoryPath is null && option.Length > "--invoice-history=".Length)
                    invoiceHistoryPath = option["--invoice-history=".Length..];
                else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length)
                    transmissionHistoryPath = option["--transmission-history=".Length..];
                else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > "--codelists=".Length)
                    codeListPath = option["--codelists=".Length..];
                else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > "--codelists-sha256=".Length)
                    codeListHash = option["--codelists-sha256=".Length..];
                else if (option.StartsWith("--eco-note-context=", StringComparison.Ordinal) && ecoNotePath is null && option.Length > "--eco-note-context=".Length)
                    ecoNotePath = option["--eco-note-context=".Length..];
                else if (option.StartsWith("--legal-fields-context=", StringComparison.Ordinal) && legalFieldsPath is null && option.Length > "--legal-fields-context=".Length)
                    legalFieldsPath = option["--legal-fields-context=".Length..];
                else if (option.StartsWith("--delivery-context=", StringComparison.Ordinal) && deliveryPath is null && option.Length > "--delivery-context=".Length)
                    deliveryPath = option["--delivery-context=".Length..];
                else if (option.StartsWith("--delivery-date-context=", StringComparison.Ordinal) && deliveryTimingPath is null && option.Length > "--delivery-date-context=".Length)
                    deliveryTimingPath = option["--delivery-date-context=".Length..];
                else if (option.StartsWith("--time-basis-context=", StringComparison.Ordinal) && timeBasisPath is null && option.Length > "--time-basis-context=".Length)
                    timeBasisPath = option["--time-basis-context=".Length..];
                else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length)
                    creationPath = option["--creation-context=".Length..];
                else if (option.StartsWith("--foreign-context=", StringComparison.Ordinal) && foreignPath is null && option.Length > "--foreign-context=".Length)
                    foreignPath = option["--foreign-context=".Length..];
                else if (option.StartsWith("--margin-context=", StringComparison.Ordinal) && marginPath is null && option.Length > "--margin-context=".Length)
                    marginPath = option["--margin-context=".Length..];
                else if (option.StartsWith("--numbering-context=", StringComparison.Ordinal) && numberingPath is null && option.Length > "--numbering-context=".Length)
                    numberingPath = option["--numbering-context=".Length..];
                else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessPath is null && option.Length > "--business-context=".Length)
                    businessPath = option["--business-context=".Length..];
                else if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                    DateOnly.TryParseExact(option["--control-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
                else return Usage();
            }
            if ((codeListPath is null) != (codeListHash is null)) return Usage();
            var package = FrenchReporting14Package.Load(args[1]);
            var codeLists = codeListPath is null ? null : FrenchReporting14CodeLists.Load(ReadInput(codeListPath), codeListHash!);
            var ecoNotes = ecoNotePath is null ? null : ReadReportingEcoNotes(ecoNotePath);
            var currency = currencyPath is null ? null : ReadTaxCurrencies(currencyPath);
            var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
            var invoiceContext = invoiceContextPath is null ? null : ReadReportingInvoiceContext(invoiceContextPath);
            var vatOptions = vatOptionPath is null ? null : ReadVatOptions(vatOptionPath);
            var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
            var registration = registrationPath is null ? null : ReadReportingRegistration(registrationPath);
            var invoiceHistory = invoiceHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14InvoiceHistory>(invoiceHistoryPath);
            var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14TransmissionHistory>(transmissionHistoryPath);
            var legalFields = legalFieldsPath is null ? null : ReadReportingLegalFields(legalFieldsPath);
            var delivery = deliveryPath is null ? null : ReadReportingDelivery(deliveryPath);
            var deliveryTiming = deliveryTimingPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14DeliveryTimingEvidence>(deliveryTimingPath);
            var timeBasis = timeBasisPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14TimeBasisEvidence>(timeBasisPath);
            var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
            var foreign = foreignPath is null ? null : ReadReportingForeign(foreignPath);
            var margin = marginPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingMarginEvidence>(marginPath);
            var numbering = numberingPath is null ? null : ReadReportingNumbering(numberingPath);
            var business = businessPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14BusinessEvidence>(businessPath);
            var result = package.Check(ReadInput(args[2]), null, currency, taxCurrency, invoiceContext, vatOptions, controlDate, declarant, registration, invoiceHistory, transmissionHistory, null, ecoNotes, legalFields, delivery, deliveryTiming, timeBasis, creation, foreign, margin, numbering, codeLists, business);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        if (args.Length == 2 && args[0] == "france-reporting-1.4-transmission-check")
        {
            var result = FrenchReporting14Validator.CheckTransmissionFields(ReadInput(args[1]));
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-fnfe-1.4-transmission-fields-only", result.Complete, result.Issues }));
            return result.Issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : result.Complete ? 0 : 3;
        }
        return null;
    }
}
