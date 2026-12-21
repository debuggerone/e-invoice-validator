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

internal static class TransactionCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length >= 3 && args[0] == "france-payment-reporting-1.5-composite")
        {
            DateOnly? controlDate = null, schemaDate = null;
            string? taxCurrencyPath = null, schemaPath = null, schemaHash = null, codeListPath = null, codeListHash = null, declarantPath = null, timestampPath = null, creationPath = null, transmissionHistoryPath = null, publicPlatformPath = null;
            foreach (var option in args.Skip(2))
            {
                if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                    DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
                else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > 17) taxCurrencyPath = option[17..];
                else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > 20) declarantPath = option[20..];
                else if (option.StartsWith("--timestamp-context=", StringComparison.Ordinal) && timestampPath is null && option.Length > 20) timestampPath = option[20..];
                else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length) creationPath = option["--creation-context=".Length..];
                else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length) transmissionHistoryPath = option["--transmission-history=".Length..];
                else if (option.StartsWith("--public-platform-context=", StringComparison.Ordinal) && publicPlatformPath is null && option.Length > "--public-platform-context=".Length) publicPlatformPath = option["--public-platform-context=".Length..];
                else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > 12) codeListPath = option[12..];
                else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > 19) codeListHash = option[19..];
                else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
                else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
                else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                         DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
                else return Usage();
            }
            if (controlDate is null || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (codeListPath is null) != (codeListHash is null)) return Usage();
            var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
            var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
            if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
            var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
            var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
            var timestamp = timestampPath is null ? null : ReadReportingTimestamp(timestampPath);
            var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
            var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingTransmissionHistory>(transmissionHistoryPath);
            var publicPlatform = publicPlatformPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingPublicPlatformEvidence>(publicPlatformPath);
            var result = FrenchPaymentReporting15Composite.Check(ReadInput(args[1]), controlDate.Value, null, taxCurrency, schema, codeLists, declarant, timestamp, new FrenchReportingExternalEvidence(creation) { TransmissionHistory = transmissionHistory, PublicPlatform = publicPlatform });
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        if (args.Length == 3 && args[0] == "france-payment-reporting-1.5-check")
        {
            if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var controlDate)) return Usage();
            var result = FrenchPaymentReporting15Validator.Check(ReadInput(args[1]), controlDate);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-payment-reporting-fields-only", result.Complete, result.Issues }));
            return result.Issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : result.Complete ? 0 : 3;
        }
        if (args.Length >= 4 && args[0] == "france-transaction-reporting-1.5-composite")
        {
            DateOnly? controlDate = null, schemaDate = null;
            bool? sellerDeclaration = null;
            string? priorPath = null;
            string? codeListPath = null, codeListHash = null, taxCurrencyPath = null, schemaPath = null, schemaHash = null, vatOptionPath = null, deliveryPath = null, profilePath = null, registrationPath = null, invoiceContextPath = null, foreignPath = null, declarantPath = null, ecoNotePath = null, numberingPath = null, timestampPath = null, legalFieldsPath = null, creationPath = null, marginPath = null, transmissionHistoryPath = null, publicPlatformPath = null;
            foreach (var option in args.Skip(2))
            {
                if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                    DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
                else if (option == "--seller-declaration" && sellerDeclaration is null) sellerDeclaration = true;
                else if (option == "--other-declaration" && sellerDeclaration is null) sellerDeclaration = false;
                else if (option.StartsWith("--prior-identities=", StringComparison.Ordinal) && priorPath is null && option.Length > 19) priorPath = option[19..];
                else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > 12) codeListPath = option[12..];
                else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > 19) codeListHash = option[19..];
                else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > 17) taxCurrencyPath = option[17..];
                else if (option.StartsWith("--vat-options=", StringComparison.Ordinal) && vatOptionPath is null && option.Length > 14) vatOptionPath = option[14..];
                else if (option.StartsWith("--delivery-context=", StringComparison.Ordinal) && deliveryPath is null && option.Length > 19) deliveryPath = option[19..];
                else if (option.StartsWith("--source-profiles=", StringComparison.Ordinal) && profilePath is null && option.Length > 18) profilePath = option[18..];
                else if (option.StartsWith("--registration-context=", StringComparison.Ordinal) && registrationPath is null && option.Length > 23) registrationPath = option[23..];
                else if (option.StartsWith("--invoice-context=", StringComparison.Ordinal) && invoiceContextPath is null && option.Length > 18) invoiceContextPath = option[18..];
                else if (option.StartsWith("--foreign-context=", StringComparison.Ordinal) && foreignPath is null && option.Length > 18) foreignPath = option[18..];
                else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > 20) declarantPath = option[20..];
                else if (option.StartsWith("--eco-note-context=", StringComparison.Ordinal) && ecoNotePath is null && option.Length > 19) ecoNotePath = option[19..];
                else if (option.StartsWith("--numbering-context=", StringComparison.Ordinal) && numberingPath is null && option.Length > 20) numberingPath = option[20..];
                else if (option.StartsWith("--timestamp-context=", StringComparison.Ordinal) && timestampPath is null && option.Length > 20) timestampPath = option[20..];
                else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length) creationPath = option["--creation-context=".Length..];
                else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length) transmissionHistoryPath = option["--transmission-history=".Length..];
                else if (option.StartsWith("--public-platform-context=", StringComparison.Ordinal) && publicPlatformPath is null && option.Length > "--public-platform-context=".Length) publicPlatformPath = option["--public-platform-context=".Length..];
                else if (option.StartsWith("--margin-context=", StringComparison.Ordinal) && marginPath is null && option.Length > "--margin-context=".Length) marginPath = option["--margin-context=".Length..];
                else if (option.StartsWith("--legal-fields-context=", StringComparison.Ordinal) && legalFieldsPath is null && option.Length > 23) legalFieldsPath = option[23..];
                else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
                else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
                else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                         DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
                else return Usage();
            }
            if (controlDate is null || sellerDeclaration is null || (codeListPath is null) != (codeListHash is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null)) return Usage();
            var prior = priorPath is null ? null : ReadPriorInvoiceIdentities(priorPath);
            var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
            var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
            var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
            if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
            var vatOptions = vatOptionPath is null ? null : ReadVatOptions(vatOptionPath);
            var delivery = deliveryPath is null ? null : ReadReportingDelivery(deliveryPath);
            var profiles = profilePath is null ? null : ReadReportingProfiles(profilePath);
            var registration = registrationPath is null ? null : ReadReportingRegistration(registrationPath);
            var invoiceContext = invoiceContextPath is null ? null : ReadReportingInvoiceContext(invoiceContextPath);
            var foreign = foreignPath is null ? null : ReadReportingForeign(foreignPath);
            var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
            var ecoNotes = ecoNotePath is null ? null : ReadReportingEcoNotes(ecoNotePath);
            var numbering = numberingPath is null ? null : ReadReportingNumbering(numberingPath);
            var timestamp = timestampPath is null ? null : ReadReportingTimestamp(timestampPath);
            var legalFields = legalFieldsPath is null ? null : ReadReportingLegalFields(legalFieldsPath);
            var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
            var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingTransmissionHistory>(transmissionHistoryPath);
            var publicPlatform = publicPlatformPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingPublicPlatformEvidence>(publicPlatformPath);
            var margin = marginPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingMarginEvidence>(marginPath);
            var result = FrenchTransactionReporting15Composite.Check(ReadInput(args[1]), controlDate.Value, sellerDeclaration, prior, null, codeLists, taxCurrency, schema, vatOptions, delivery, profiles, registration, invoiceContext, foreign, declarant, ecoNotes, numbering, timestamp, legalFields, new FrenchReportingExternalEvidence(creation, margin) { TransmissionHistory = transmissionHistory, PublicPlatform = publicPlatform });
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        if ((args.Length is 2 or 3) && args[0] == "france-transaction-reporting-1.5-check")
        {
            DateOnly? controlDate = null;
            if (args.Length == 3)
            {
                if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                    !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)) return Usage();
                controlDate = parsedDate;
            }
            var xml = ReadInput(args[1]);
            var result = FrenchTransactionReporting15Validator.Check(xml);
            var references = FrenchTransactionReporting15Validator.CheckReferences(xml);
            var numbers = FrenchTransactionReporting15Validator.CheckNumbers(xml);
            var dates = controlDate is null ? null : FrenchTransactionReporting15Validator.CheckDates(xml, controlDate.Value);
            var issues = result.Issues.Concat(references.Issues).Concat(numbers.Issues).Concat(dates?.Issues ?? []).ToArray();
            var complete = result.Complete && references.Complete && numbers.Complete && (dates?.Complete ?? true);
            Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-transaction-reporting-fields-only", Complete = complete, Issues = issues }));
            return issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : complete ? 0 : 3;
        }
        if ((args.Length is 2 or 3) && args[0] == "france-reporting-1.5-check")
        {
            DateOnly? controlDate = null;
            if (args.Length == 3)
            {
                if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                    !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)) return Usage();
                controlDate = parsedDate;
            }
            var xml = ReadInput(args[1]);
            var result = FrenchReporting15Supplement.CheckXml(xml);
            var timing = controlDate is null ? null : FrenchReporting15Supplement.CheckXmlTiming(xml, controlDate.Value);
            var complete = result.Complete && (timing?.Complete ?? true);
            var issues = result.Issues.Concat(timing?.Issues ?? []).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new { scope = controlDate is null ? "selected-reporting-fields-only" : "selected-reporting-fields-and-timing", Complete = complete, Issues = issues }));
            return !complete ? 3 : issues.Length > 0 ? 2 : 0;
        }
        return null;
    }
}
