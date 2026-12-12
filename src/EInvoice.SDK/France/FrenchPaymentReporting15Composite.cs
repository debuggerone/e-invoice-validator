// Combines selected French payment-reporting checks on a single captured document.

using System.Security.Cryptography;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected payment-reporting diagnostics with an explicit overall coverage state.</summary>
public sealed record FrenchPaymentReporting15CompositeResult(string Outcome, string InputSha256, IReadOnlyList<Issue> Issues)
{
    /// <summary>The selected checks do not yet establish complete reporting conformance.</summary>
    public bool FullCoverageEstablished => false;
    /// <summary>Whether the exact captured input was completely checked against the selected schema.</summary>
    public bool SelectedSchemaChecked { get; init; }
    /// <summary>Identity of the authenticated schema descriptor, when available.</summary>
    public string? SchemaDescriptorSha256 { get; init; }
    /// <summary>Identity of the trusted code-list descriptor, when supplied.</summary>
    public string? CodeListDescriptorSha256 { get; init; }
}

/// <summary>Combines the available transmission, timing and payment rules without claiming full coverage.</summary>
public static class FrenchPaymentReporting15Composite
{
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits = null) =>
        Check(xml, controlDate, inputLimits, null, null);

    /// <summary>Also checks caller-supplied currency evidence and an explicitly selected trusted schema.</summary>
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits,
        FrenchReportingTaxCurrencyEvidence? currencyEvidence, FrenchExchangeSchemaValidator? schema) =>
        Check(xml, controlDate, inputLimits, currencyEvidence, schema, null);

    /// <summary>Also checks present payment currency codes against an authenticated code list.</summary>
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits,
        FrenchReportingTaxCurrencyEvidence? currencyEvidence, FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists) =>
        Check(xml, controlDate, inputLimits, currencyEvidence, schema, codeLists, null);

    /// <summary>Also checks the declarant using report-bound INSEE evidence.</summary>
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits,
        FrenchReportingTaxCurrencyEvidence? currencyEvidence, FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists,
        FrenchReportingDeclarantEvidence? declarantEvidence) =>
        Check(xml, controlDate, inputLimits, currencyEvidence, schema, codeLists, declarantEvidence, null);

    /// <summary>Also checks the report creation timestamp's authenticated time basis.</summary>
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits,
        FrenchReportingTaxCurrencyEvidence? currencyEvidence, FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingTimestampEvidence? timestampEvidence) =>
        Check(xml, controlDate, inputLimits, currencyEvidence, schema, codeLists, declarantEvidence, timestampEvidence, null);

    /// <summary>Also checks creation facts bound to the captured report.</summary>
    public static FrenchPaymentReporting15CompositeResult Check(byte[] xml, DateOnly controlDate, XmlInputLimits? inputLimits,
        FrenchReportingTaxCurrencyEvidence? currencyEvidence, FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists,
        FrenchReportingDeclarantEvidence? declarantEvidence, FrenchReportingTimestampEvidence? timestampEvidence, FrenchReportingExternalEvidence? externalEvidence)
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
        var timing = FrenchReporting15Supplement.CheckXmlTiming(snapshot, controlDate);
        var payment = FrenchPaymentReporting15Validator.Check(snapshot, controlDate, currencyEvidence);
        var currencies = FrenchPaymentReporting15Validator.CheckCurrencies(snapshot, codeLists);
        var schemaResult = schema?.CheckReporting(snapshot, limits);
        // Payment checks preserve individually established rule violations when another field is incomplete.
        var decisive = transmission.Complete ? transmission.Issues.FirstOrDefault(IsRuleError) : null;
        decisive ??= transmissionIds.Issues.FirstOrDefault(IsRuleError);
        decisive ??= transmissionHistory.Issues.FirstOrDefault(IsRuleError);
        decisive ??= publicPlatform.Issues.FirstOrDefault(IsRuleError);
        decisive ??= declarant.Issues.FirstOrDefault(IsRuleError);
        decisive ??= timestamp.Issues.FirstOrDefault(IsRuleError);
        decisive ??= creation.Issues.FirstOrDefault(IsRuleError);
        decisive ??= timing.Issues.FirstOrDefault(IsRuleError);
        decisive ??= payment.Issues.FirstOrDefault(IsRuleError);
        decisive ??= currencies.Issues.FirstOrDefault(IsRuleError);
        if (schemaResult is { Complete: true, SchemaConformant: false })
            decisive ??= schemaResult.Issues.FirstOrDefault(i => i.Severity == "error") ?? new Issue("xsd", "error", "The selected reporting schema rejected the input.");
        var unusedMargin = externalEvidence?.Margin is null ? Array.Empty<Issue>() : [new Issue("france-reporting-1.5", "information", "Margin evidence cannot be applied to payment reporting.", "FR-PPF-G1-57")];
        var issues = transmission.Issues.Concat(transmissionIds.Issues).Concat(transmissionHistory.Issues).Concat(publicPlatform.Issues).Concat(declarant.Issues).Concat(timestamp.Issues).Concat(creation.Issues).Concat(unusedMargin).Concat(timing.Issues).Concat(payment.Issues).Concat(currencies.Issues).Concat(schemaResult?.Issues ?? []).Take(1001).ToArray();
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
            SelectedSchemaChecked = schemaResult?.Complete == true,
            SchemaDescriptorSha256 = schema?.DescriptorSha256,
            CodeListDescriptorSha256 = codeLists?.DescriptorSha256
        };
    }

    private static bool IsRuleError(Issue issue) => issue.Severity == "error" && issue.Rule is not null;
}
