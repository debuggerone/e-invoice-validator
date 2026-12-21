using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliOutput;
using static CliFiles;
using static FrenchPackage;
using static CdarInputs;
using static InvoiceInputs;
using static ReportingTaxInputs;
using static ChorusInputs;
using static BusinessContextInputs;

internal static class InvoiceCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length >= 3 && args[0] == "france-1.4-invoice")
        {
            string? manifestHash = null, publicKeyPath = null, signaturePath = null, contextPath = null;
            DateOnly? paymentDate = null;
            foreach (var option in args.Skip(3))
            {
                if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && manifestHash is null) manifestHash = option["--manifest-sha256=".Length..];
                else if (option.StartsWith("--public-key=", StringComparison.Ordinal) && publicKeyPath is null) publicKeyPath = option["--public-key=".Length..];
                else if (option.StartsWith("--signature=", StringComparison.Ordinal) && signaturePath is null) signaturePath = option["--signature=".Length..];
                else if (option.StartsWith("--payment-date=", StringComparison.Ordinal) && paymentDate is null && DateOnly.TryParseExact(option["--payment-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate)) paymentDate = parsedPaymentDate;
                else if (option.StartsWith("--context=", StringComparison.Ordinal) && contextPath is null && option.Length > "--context=".Length) contextPath = option["--context=".Length..];
                else return Usage();
            }
            if ((manifestHash is null && (publicKeyPath is null || signaturePath is null)) ||
                (manifestHash is not null && (publicKeyPath is not null || signaturePath is not null))) return Usage();
            var invoice = ReadInput(args[2], FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits.MaxBytes);
            var paymentEvidence = paymentDate is null ? null : new FrenchInvoice14PaymentEvidence(Convert.ToHexString(SHA256.HashData(invoice)), paymentDate.Value);
            FrenchInvoice14ExternalEvidence? context = null;
            if (contextPath is not null)
            {
                var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, MaxDepth = 8 };
                options.Converters.Add(new JsonStringEnumConverter<FrenchNoteMeaning>(allowIntegerValues: false));
                context = JsonSerializer.Deserialize<FrenchInvoice14ExternalEvidence>(ReadCdarContextJson(contextPath), options)
                    ?? throw new InvalidDataException("Missing French invoice context.");
            }
            var check = new FrenchInvoice14Validator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash)).Check(invoice, paymentEvidence, context);
            Console.WriteLine(JsonSerializer.Serialize(check, new JsonSerializerOptions { WriteIndented = true }));
            return check.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };
        }

        if (args.Length >= 4 && args[0] == "france-1.5-invoice" &&
            (args[3] is "--b2c-international" or "--other-processing"))
        {
            bool? listed = null;
            bool? buyerListed = null;
            bool? franchise = null;
            bool? b2b = null;
            bool? expectsStatuses = null;
            bool? sellerSirenActive = null, buyerSirenActive = null;
            bool? duplicate = null;
            DateOnly? invoiceDate = null, validationDate = null, actualPaymentDate = null, schemaDate = null;
            FrenchInvoice15CurrencyPrecision? currencyPrecision = null;
            string? vatInclusivePath = null, currencyPrecisionPath = null, currencyPrecisionHash = null, accountingVatPath = null, vatCategoryPath = null, cardDatePath = null, boundNoteMeaningsPath = null, boundNoteContentPath = null, sellerDirectoryPath = null, buyerDirectoryPath = null;
            string? priceChangePath = null, adjustmentMeaningPath = null, effectivePricePath = null, typedPriceVatPath = null, vatBreakdownPath = null, vatAdjustmentPath = null, vatTotalPath = null;
            var chorus = false;
            var largeInput = false;
            string? codeListPath = null, codeListHash = null, groupGrossPath = null, noteMeaningsPath = null, businessContextPath = null, deliverySirensPath = null, noteContentPath = null, chorusBuyerSiren = null, chorusDirectoryPath = null, sellerLegalSiren = null, buyerLegalSiren = null, publicKeyPath = null, signaturePath = null, manifestHash = null, schemaPath = null, schemaHash = null, correctionEvidencePath = null;
            foreach (var option in args.Skip(4))
            {
                if (option is "--seller-listed" or "--seller-not-listed")
                {
                    if (listed is not null) return Usage();
                    listed = option == "--seller-listed";
                }
                else if (option == "--chorus-pro" && !chorus) chorus = true;
                else if (option == "--large-input" && !largeInput) largeInput = true;
                else if (option is "--b2b" or "--not-b2b")
                {
                    if (b2b is not null) return Usage();
                    b2b = option == "--b2b";
                }
                else if (option is "--expect-statuses" or "--no-statuses")
                {
                    if (expectsStatuses is not null) return Usage();
                    expectsStatuses = option == "--expect-statuses";
                }
                else if (option is "--seller-siren-active" or "--seller-siren-inactive")
                {
                    if (sellerSirenActive is not null) return Usage();
                    sellerSirenActive = option == "--seller-siren-active";
                }
                else if (option is "--buyer-siren-active" or "--buyer-siren-inactive")
                {
                    if (buyerSirenActive is not null) return Usage();
                    buyerSirenActive = option == "--buyer-siren-active";
                }
                else if (option is "--buyer-listed" or "--buyer-not-listed")
                {
                    if (buyerListed is not null) return Usage();
                    buyerListed = option == "--buyer-listed";
                }
                else if (option is "--seller-franchise" or "--seller-not-franchise")
                {
                    if (franchise is not null) return Usage();
                    franchise = option == "--seller-franchise";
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
                else if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && groupGrossPath is null) groupGrossPath = option[14..];
                else if (option.StartsWith("--correction-evidence=", StringComparison.Ordinal) && correctionEvidencePath is null && option.Length > "--correction-evidence=".Length) correctionEvidencePath = option["--correction-evidence=".Length..];
                else if (option.StartsWith("--note-meanings=", StringComparison.Ordinal) && noteMeaningsPath is null) noteMeaningsPath = option[16..];
                else if (option.StartsWith("--note-meanings-evidence=", StringComparison.Ordinal) && boundNoteMeaningsPath is null && option.Length > "--note-meanings-evidence=".Length) boundNoteMeaningsPath = option["--note-meanings-evidence=".Length..];
                else if (option.StartsWith("--seller-directory-evidence=", StringComparison.Ordinal) && sellerDirectoryPath is null && option.Length > "--seller-directory-evidence=".Length) sellerDirectoryPath = option["--seller-directory-evidence=".Length..];
                else if (option.StartsWith("--buyer-directory-evidence=", StringComparison.Ordinal) && buyerDirectoryPath is null && option.Length > "--buyer-directory-evidence=".Length) buyerDirectoryPath = option["--buyer-directory-evidence=".Length..];
                else if (option.StartsWith("--required-note-content=", StringComparison.Ordinal) && noteContentPath is null) noteContentPath = option[24..];
                else if (option.StartsWith("--required-note-content-evidence=", StringComparison.Ordinal) && boundNoteContentPath is null && option.Length > "--required-note-content-evidence=".Length) boundNoteContentPath = option["--required-note-content-evidence=".Length..];
                else if (option.StartsWith("--chorus-buyer-siren=", StringComparison.Ordinal) && chorusBuyerSiren is null) chorusBuyerSiren = option["--chorus-buyer-siren=".Length..];
                else if (option.StartsWith("--seller-legal-siren=", StringComparison.Ordinal) && sellerLegalSiren is null) sellerLegalSiren = option["--seller-legal-siren=".Length..];
                else if (option.StartsWith("--buyer-legal-siren=", StringComparison.Ordinal) && buyerLegalSiren is null) buyerLegalSiren = option["--buyer-legal-siren=".Length..];
                else if (option.StartsWith("--chorus-directory=", StringComparison.Ordinal) && chorusDirectoryPath is null) chorusDirectoryPath = option["--chorus-directory=".Length..];
                else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessContextPath is null) businessContextPath = option[19..];
                else if (option.StartsWith("--delivery-sirens=", StringComparison.Ordinal) && deliverySirensPath is null) deliverySirensPath = option[18..];
                else if (option.StartsWith("--price-change-evidence=", StringComparison.Ordinal) && priceChangePath is null && option.Length > "--price-change-evidence=".Length) priceChangePath = option["--price-change-evidence=".Length..];
                else if (option.StartsWith("--adjustment-meaning-evidence=", StringComparison.Ordinal) && adjustmentMeaningPath is null && option.Length > "--adjustment-meaning-evidence=".Length) adjustmentMeaningPath = option["--adjustment-meaning-evidence=".Length..];
                else if (option.StartsWith("--effective-price-evidence=", StringComparison.Ordinal) && effectivePricePath is null && option.Length > "--effective-price-evidence=".Length) effectivePricePath = option["--effective-price-evidence=".Length..];
                else if (option.StartsWith("--typed-price-vat-evidence=", StringComparison.Ordinal) && typedPriceVatPath is null && option.Length > "--typed-price-vat-evidence=".Length) typedPriceVatPath = option["--typed-price-vat-evidence=".Length..];
                else if (option.StartsWith("--vat-breakdown-evidence=", StringComparison.Ordinal) && vatBreakdownPath is null && option.Length > "--vat-breakdown-evidence=".Length) vatBreakdownPath = option["--vat-breakdown-evidence=".Length..];
                else if (option.StartsWith("--vat-inclusive-total=", StringComparison.Ordinal) && vatTotalPath is null && option.Length > "--vat-inclusive-total=".Length) vatTotalPath = option["--vat-inclusive-total=".Length..];
                else if (option.StartsWith("--vat-inclusive-adjustments=", StringComparison.Ordinal) && vatAdjustmentPath is null && option.Length > "--vat-inclusive-adjustments=".Length) vatAdjustmentPath = option["--vat-inclusive-adjustments=".Length..];
                else if (option.StartsWith("--accounting-vat-evidence=", StringComparison.Ordinal) && accountingVatPath is null && option.Length > "--accounting-vat-evidence=".Length) accountingVatPath = option["--accounting-vat-evidence=".Length..];
                else if (option.StartsWith("--vat-category-evidence=", StringComparison.Ordinal) && vatCategoryPath is null && option.Length > "--vat-category-evidence=".Length) vatCategoryPath = option["--vat-category-evidence=".Length..];
                else if (option.StartsWith("--card-date-evidence=", StringComparison.Ordinal) && cardDatePath is null && option.Length > "--card-date-evidence=".Length) cardDatePath = option["--card-date-evidence=".Length..];
                else if (option.StartsWith("--vat-inclusive-lines=", StringComparison.Ordinal) && vatInclusivePath is null && option.Length > "--vat-inclusive-lines=".Length) vatInclusivePath = option["--vat-inclusive-lines=".Length..];
                else if (option.StartsWith("--currency-precision-list=", StringComparison.Ordinal) && currencyPrecisionPath is null && option.Length > "--currency-precision-list=".Length) currencyPrecisionPath = option["--currency-precision-list=".Length..];
                else if (option.StartsWith("--currency-precision-sha256=", StringComparison.Ordinal) && currencyPrecisionHash is null && option.Length > "--currency-precision-sha256=".Length) currencyPrecisionHash = option["--currency-precision-sha256=".Length..];
                else if (option.StartsWith("--currency-precision=", StringComparison.Ordinal) && currencyPrecision is null)
                {
                    var value = option["--currency-precision=".Length..];
                    if (value.Length != 5 || value[3] != ':' || value[4] is < '0' or > '6' || value[..3].Any(c => c is < 'A' or > 'Z')) return Usage();
                    currencyPrecision = new(value[..3], value[4] - '0');
                }
                else if (option.StartsWith("--invoice-date=", StringComparison.Ordinal) && invoiceDate is null &&
                         DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedInvoiceDate)) invoiceDate = parsedInvoiceDate;
                else if (option.StartsWith("--validation-date=", StringComparison.Ordinal) && validationDate is null &&
                         DateOnly.TryParseExact(option[18..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedValidationDate)) validationDate = parsedValidationDate;
                else if (option.StartsWith("--actual-payment-date=", StringComparison.Ordinal) && actualPaymentDate is null &&
                         DateOnly.TryParseExact(option["--actual-payment-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate)) actualPaymentDate = parsedPaymentDate;
                else if (option is "--duplicate" or "--not-duplicate")
                {
                    if (duplicate is not null) return Usage();
                    duplicate = option == "--duplicate";
                }
                else return Usage();
            }
            if ((codeListPath is null) != (codeListHash is null) || (currencyPrecisionPath is null) != (currencyPrecisionHash is null) || (publicKeyPath is null) != (signaturePath is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (noteMeaningsPath is not null && boundNoteMeaningsPath is not null) || (noteContentPath is not null && boundNoteContentPath is not null) || (sellerDirectoryPath is not null && sellerSirenActive is not null) || (buyerDirectoryPath is not null && buyerSirenActive is not null) || ((buyerListed is not null || chorusBuyerSiren is not null || chorusDirectoryPath is not null) && !chorus) || (b2b == true && args[3] == "--b2c-international")) return Usage();
            var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
            var precisionTable = currencyPrecisionPath is null ? null : FrenchInvoice15CurrencyPrecisionTable.Load(ReadInput(currencyPrecisionPath, 1_000_000), currencyPrecisionHash!);
            var inputLimits = FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits;
            var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
            if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
            var validator = new French15CompositeValidator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash), null, inputLimits, schema);
            var invoiceContext = invoiceDate is null && validationDate is null && duplicate is null && currencyPrecision is null && precisionTable is null && vatInclusivePath is null && priceChangePath is null && adjustmentMeaningPath is null && effectivePricePath is null && typedPriceVatPath is null && vatBreakdownPath is null && vatAdjustmentPath is null && vatTotalPath is null && accountingVatPath is null && vatCategoryPath is null && cardDatePath is null && boundNoteMeaningsPath is null && boundNoteContentPath is null && sellerDirectoryPath is null && buyerDirectoryPath is null ? null :
                new FrenchInvoiceContext15Evidence(invoiceDate, validationDate, duplicate)
                {
                    AccountingVat = accountingVatPath is null ? null : ReadLinePriceEvidence<FrenchAccountingVat15Evidence>(accountingVatPath),
                    VatCategory = vatCategoryPath is null ? null : ReadLinePriceEvidence<FrenchVatCategory15Evidence>(vatCategoryPath),
                    NoteMeanings = boundNoteMeaningsPath is null ? null : ReadBoundNoteMeanings(boundNoteMeaningsPath),
                    RequiredNoteContent = boundNoteContentPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15NoteContentEvidence>(boundNoteContentPath),
                    SellerDirectory = sellerDirectoryPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15DirectoryEvidence>(sellerDirectoryPath),
                    BuyerDirectory = buyerDirectoryPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15DirectoryEvidence>(buyerDirectoryPath),
                    CurrencyPrecision = currencyPrecision,
                    CurrencyPrecisionTable = precisionTable,
                    VatInclusiveLines = vatInclusivePath is null ? null : ReadVatInclusiveLines(vatInclusivePath),
                    PriceChangeLines = priceChangePath is null ? null : ReadLinePriceEvidence<FrenchInvoice15PriceChangeEvidence>(priceChangePath),
                    AdjustmentMeanings = adjustmentMeaningPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15AdjustmentMeaningEvidence>(adjustmentMeaningPath),
                    EffectivePrices = effectivePricePath is null ? null : ReadLinePriceEvidence<FrenchInvoice15EffectivePriceEvidence>(effectivePricePath),
                    TypedPriceVat = typedPriceVatPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15TypedPriceVatEvidence>(typedPriceVatPath),
                    VatBreakdowns = vatBreakdownPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatBreakdownEvidence>(vatBreakdownPath),
                    VatInclusiveAdjustments = vatAdjustmentPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatInclusiveAdjustmentEvidence>(vatAdjustmentPath),
                    VatInclusiveTotal = vatTotalPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatInclusiveTotalEvidence>(vatTotalPath)
                };
            if (cardDatePath is not null)
            {
                var cardDate = ReadCardDateEvidence(cardDatePath);
                invoiceContext = invoiceContext! with { CardDateInputSha256 = cardDate.Hash, CardDateFormats = cardDate.Formats, CardDateYears = cardDate.Years };
            }
            var invoiceBytes = ReadInput(args[2], inputLimits.MaxBytes);
            if (invoiceContext is not null && duplicate is bool duplicateResult)
            {
                try
                {
                    var lookupIdentity = FrenchInvoiceContext15.ReadIdentity(invoiceBytes);
                    if (lookupIdentity is not null)
                        invoiceContext = invoiceContext with { DuplicateEvidence = new FrenchInvoice15DuplicateEvidence(
                            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(invoiceBytes)), lookupIdentity, duplicateResult) };
                }
                catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
            }
            var result = validator.CheckInvoiceWithCorrectionEvidence(invoiceBytes, args[3] == "--b2c-international", listed,
                correctionEvidencePath is null ? null : ReadCorrectionEvidence(correctionEvidencePath), codeLists, chorus, buyerListed,
                context: invoiceContext, sellerInFranchise: franchise, businessContext: businessContextPath is null ? null : ReadFrenchBusinessContext(businessContextPath, invoiceBytes),
                groupGrossAmounts: groupGrossPath is null ? null : ReadGroupGross(groupGrossPath),
                noteMeanings: noteMeaningsPath is null ? null : ReadNoteMeanings(noteMeaningsPath), processedAsB2B: b2b,
                expectsLifecycleStatuses: expectsStatuses, sellerDirectoryActive: sellerSirenActive, buyerDirectoryActive: buyerSirenActive,
                deliverySirens: deliverySirensPath is null ? null : ReadGroupGross(deliverySirensPath, "Delivery SIREN"),
                requiredNoteContent: noteContentPath is null ? null : ReadRequiredNoteContent(noteContentPath), chorusBuyerSiren: chorusBuyerSiren,
                chorusDirectoryEvidence: chorusDirectoryPath is null ? null : ReadChorusDirectoryEvidence(chorusDirectoryPath),
                sellerLegalSiren: sellerLegalSiren, buyerLegalSiren: buyerLegalSiren, actualPaymentDate: actualPaymentDate);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Outcome == "rejected" ? 2 : 3;
        }
        return null;
    }
}
