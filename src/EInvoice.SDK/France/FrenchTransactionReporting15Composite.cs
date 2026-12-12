// Combines selected French transaction-reporting checks on one captured document.
using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected transaction-reporting findings and explicit overall coverage state.</summary>
public sealed record FrenchTransactionReporting15CompositeResult(string Outcome, string InputSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>These selected checks do not establish complete reporting conformance.</summary>
    public bool FullCoverageEstablished => false;
    /// <summary>Identity of the trusted code-list descriptor used for this assessment, when supplied.</summary>
    public string? CodeListDescriptorSha256 { get; init; }
    /// <summary>Whether the exact captured input was completely checked against the selected schema.</summary>
    public bool SelectedSchemaChecked { get; init; }
    /// <summary>Identity of the authenticated schema descriptor, when available.</summary>
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Applies available transaction checks to one immutable input snapshot.</summary>
public static class FrenchTransactionReporting15Composite
{
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits = null) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, null);

    /// <summary>Also checks currencies against an independently trusted code-list descriptor.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, null);

    /// <summary>Also checks tax-total currency using authenticated evidence bound to the exact input.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, null);

    /// <summary>Optionally validates the captured input with an explicitly selected trusted schema.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema, null);

    /// <summary>Also checks VAT-on-debits requirements with authenticated report-bound business evidence.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema, vatOptionEvidence, null);

    /// <summary>Also checks delivery-address requirements with authenticated report-bound business evidence.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema, vatOptionEvidence, deliveryEvidence, null);

    /// <summary>Also checks reporting-profile mappings using authenticated source evidence.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, null);

    /// <summary>Also checks French VAT registration and SIREN facts bound to the captured report.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, null);

    /// <summary>Also checks conditional invoice fields using authenticated report-bound business facts.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, null);

    /// <summary>Also checks foreign party identifiers using report-bound source identity facts.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence, null);

    /// <summary>Also checks the declarant using report-bound INSEE evidence.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence, declarantEvidence, null);

    /// <summary>Also checks environmental-tax note wording with report-bound facts.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingEcoNoteEvidence? ecoNoteEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence, declarantEvidence, ecoNoteEvidence, null);

    /// <summary>Also checks mandated and statutory numbering with authenticated evidence.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema,
            vatOptionEvidence, deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence,
            declarantEvidence, ecoNoteEvidence, numberingEvidence, null);

    /// <summary>Also checks the report creation timestamp's authenticated time basis.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence, FrenchReportingTimestampEvidence? timestampEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema, vatOptionEvidence,
            deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence, declarantEvidence, ecoNoteEvidence, numberingEvidence, timestampEvidence, null);

    /// <summary>Also checks selected international B2B legal header obligations.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence, FrenchReportingTimestampEvidence? timestampEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence) =>
        Check(xml, controlDate, sellerDeclaration, priorAccepted, inputLimits, codeLists, taxCurrencyEvidence, schema, vatOptionEvidence,
            deliveryEvidence, profileEvidence, registrationEvidence, invoiceContextEvidence, foreignEvidence, declarantEvidence, ecoNoteEvidence, numberingEvidence, timestampEvidence, legalFieldsEvidence, null);

    /// <summary>Also checks authenticated report creation and margin facts.</summary>
    public static FrenchTransactionReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, bool? sellerDeclaration,
        IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted, XmlInputLimits? inputLimits, French15CodeLists? codeLists,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchExchangeSchemaValidator? schema,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReportingProfileEvidence? profileEvidence, FrenchReportingRegistrationEvidence? registrationEvidence,
        FrenchReportingInvoiceContextEvidence? invoiceContextEvidence, FrenchReportingForeignEvidence? foreignEvidence,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence, FrenchReportingTimestampEvidence? timestampEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingExternalEvidence? externalEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var limits = inputLimits ?? new XmlInputLimits();
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (xml.Length > limits.MaxBytes)
            return new("incomplete", "", [new Issue("france-reporting-1.5", "information", "The reporting document exceeds the configured byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        var transmission = FrenchReporting15Supplement.CheckXml(snapshot, externalEvidence?.PublicPlatform);
        var transmissionIds = FrenchReporting15Supplement.CheckTransmissionIdentifiers(snapshot);
        var transmissionHistory = FrenchReporting15TransmissionUniqueness.Check(snapshot, externalEvidence?.TransmissionHistory);
        var publicPlatform = FrenchReporting15PublicPlatform.Check(snapshot, externalEvidence?.PublicPlatform);
        var declarant = FrenchReporting15Declarant.Check(snapshot, controlDate, declarantEvidence);
        var timestamp = FrenchReporting15Timestamp.Check(snapshot, timestampEvidence);
        var creation = FrenchReporting15Creation.Check(snapshot, externalEvidence?.Creation);
        var margin = FrenchTransactionReporting15Validator.CheckMargin(snapshot, externalEvidence?.Margin);
        var timing = FrenchReporting15Supplement.CheckXmlTiming(snapshot, controlDate);
        var boundTaxCurrencies = taxCurrencyEvidence?.CurrencyByGroup is { Count: <= 10000 } currenciesByGroup &&
            string.Equals(taxCurrencyEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) ? currenciesByGroup : null;
        var transaction = FrenchTransactionReporting15Validator.Check(snapshot, boundTaxCurrencies);
        var dates = FrenchTransactionReporting15Validator.CheckDates(snapshot, controlDate);
        var numbers = FrenchTransactionReporting15Validator.CheckNumbers(snapshot);
        var references = FrenchTransactionReporting15Validator.CheckReferences(snapshot);
        var duplicates = FrenchTransactionReporting15Validator.CheckDuplicates(snapshot, sellerDeclaration, priorAccepted);
        var numbering = FrenchTransactionReporting15Validator.CheckNumbering(snapshot, numberingEvidence);
        var currencies = FrenchTransactionReporting15Validator.CheckCurrencies(snapshot, codeLists);
        var countries = FrenchTransactionReporting15Validator.CheckCountries(snapshot, codeLists);
        var foreignIdentifiers = FrenchTransactionReporting15Validator.CheckForeignIdentifiers(snapshot, foreignEvidence);
        var noteSubjects = FrenchTransactionReporting15Validator.CheckNoteSubjects(snapshot, codeLists);
        var ecoNotes = FrenchTransactionReporting15Validator.CheckEcoNotes(snapshot, ecoNoteEvidence);
        var taxCurrency = FrenchTransactionReporting15Validator.CheckTaxCurrency(snapshot, taxCurrencyEvidence);
        var vatOption = FrenchTransactionReporting15Validator.CheckVatOption(snapshot, vatOptionEvidence);
        var invoiceContext = FrenchTransactionReporting15Validator.CheckInvoiceContext(snapshot, controlDate, invoiceContextEvidence);
        var delivery = FrenchTransactionReporting15Validator.CheckDelivery(snapshot, controlDate, deliveryEvidence);
        var deliveryDate = FrenchTransactionReporting15Validator.CheckDeliveryDate(snapshot, deliveryEvidence);
        var sourceProfiles = FrenchTransactionReporting15Validator.CheckSourceProfiles(snapshot, profileEvidence);
        var mandatory = FrenchTransactionReporting15Validator.CheckMandatoryFields(snapshot, controlDate);
        var legalFields = FrenchTransactionReporting15Validator.CheckLegalHeaderFields(snapshot, controlDate, legalFieldsEvidence);
        var legalOccurrences = FrenchTransactionReporting15Validator.CheckLegalOccurrences(snapshot, controlDate, legalFieldsEvidence);
        var taxDetails = FrenchTransactionReporting15Validator.CheckTaxDetails(snapshot);
        var registration = FrenchTransactionReporting15Validator.CheckRegistration(snapshot, registrationEvidence);
        var structure = FrenchTransactionReporting15Validator.CheckInvoiceStructure(snapshot);
        var schemaResult = schema?.CheckReporting(snapshot, limits);
        // A processing failure or missing context is not itself a rule rejection.
        var decisive = transmission.Complete ? transmission.Issues.FirstOrDefault(IsRuleError) : null;
        decisive ??= transmissionIds.Issues.FirstOrDefault(IsRuleError);
        decisive ??= transmissionHistory.Issues.FirstOrDefault(IsRuleError);
        decisive ??= publicPlatform.Issues.FirstOrDefault(IsRuleError);
        decisive ??= declarant.Issues.FirstOrDefault(IsRuleError);
        decisive ??= timestamp.Issues.FirstOrDefault(IsRuleError);
        decisive ??= creation.Issues.FirstOrDefault(IsRuleError);
        decisive ??= margin.Issues.FirstOrDefault(IsRuleError);
        decisive ??= timing.Issues.FirstOrDefault(IsRuleError);
        decisive ??= transaction.Issues.FirstOrDefault(IsRuleError);
        decisive ??= dates.Issues.FirstOrDefault(IsRuleError);
        decisive ??= numbers.Issues.FirstOrDefault(IsRuleError);
        decisive ??= references.Issues.FirstOrDefault(IsRuleError);
        decisive ??= duplicates.Issues.FirstOrDefault(IsRuleError);
        decisive ??= numbering.Issues.FirstOrDefault(IsRuleError);
        decisive ??= currencies.Issues.FirstOrDefault(IsRuleError);
        decisive ??= countries.Issues.FirstOrDefault(IsRuleError);
        decisive ??= foreignIdentifiers.Issues.FirstOrDefault(IsRuleError);
        decisive ??= noteSubjects.Issues.FirstOrDefault(IsRuleError);
        decisive ??= ecoNotes.Issues.FirstOrDefault(IsRuleError);
        decisive ??= taxCurrency.Issues.FirstOrDefault(IsRuleError);
        decisive ??= vatOption.Issues.FirstOrDefault(IsRuleError);
        decisive ??= invoiceContext.Issues.FirstOrDefault(IsRuleError);
        decisive ??= delivery.Issues.FirstOrDefault(IsRuleError);
        decisive ??= deliveryDate.Issues.FirstOrDefault(IsRuleError);
        decisive ??= sourceProfiles.Issues.FirstOrDefault(IsRuleError);
        decisive ??= mandatory.Issues.FirstOrDefault(IsRuleError);
        decisive ??= legalFields.Issues.FirstOrDefault(IsRuleError);
        decisive ??= legalOccurrences.Issues.FirstOrDefault(IsRuleError);
        decisive ??= taxDetails.Issues.FirstOrDefault(IsRuleError);
        decisive ??= registration.Issues.FirstOrDefault(IsRuleError);
        decisive ??= structure.Issues.FirstOrDefault(IsRuleError);
        if (schemaResult is { Complete: true, SchemaConformant: false })
            decisive ??= schemaResult.Issues.FirstOrDefault(i => i.Severity == "error") ?? new Issue("xsd", "error", "The selected reporting schema rejected the input.");
        var issues = transmission.Issues.Concat(transmissionIds.Issues).Concat(transmissionHistory.Issues).Concat(publicPlatform.Issues).Concat(declarant.Issues).Concat(timestamp.Issues).Concat(creation.Issues).Concat(margin.Issues).Concat(timing.Issues).Concat(transaction.Issues).Concat(dates.Issues)
            .Concat(numbers.Issues).Concat(references.Issues).Concat(duplicates.Issues).Concat(numbering.Issues).Concat(currencies.Issues).Concat(countries.Issues).Concat(foreignIdentifiers.Issues).Concat(taxCurrency.Issues)
            .Concat(noteSubjects.Issues).Concat(ecoNotes.Issues).Concat(vatOption.Issues).Concat(invoiceContext.Issues).Concat(delivery.Issues).Concat(deliveryDate.Issues).Concat(sourceProfiles.Issues).Concat(mandatory.Issues).Concat(legalFields.Issues).Concat(legalOccurrences.Issues).Concat(taxDetails.Issues).Concat(registration.Issues).Concat(structure.Issues).Concat(schemaResult?.Issues ?? []).Take(1001).ToArray();
        if (decisive is not null && issues.Length < 1000 && !issues.Contains(decisive)) issues = [.. issues, decisive];
        if (issues.Length > 1000)
        {
            var limited = issues.Take(999).ToList();
            if (decisive is not null && !limited.Contains(decisive)) limited[^1] = decisive;
            limited.Add(new Issue("france-reporting-1.5", "information", "Combined diagnostics were truncated at 1000 entries."));
            issues = limited.ToArray();
        }
        return new(decisive is null ? "incomplete" : "rejected", hash, Array.AsReadOnly(issues))
        {
            CodeListDescriptorSha256 = codeLists?.DescriptorSha256,
            SelectedSchemaChecked = schemaResult?.Complete == true,
            SchemaDescriptorSha256 = schema?.DescriptorSha256
        };
    }

    private static bool IsRuleError(Issue issue) => issue.Severity == "error" && issue.Rule is not null;
}
