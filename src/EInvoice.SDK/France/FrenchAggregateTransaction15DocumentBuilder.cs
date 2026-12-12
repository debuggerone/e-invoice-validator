// Builds selected flow 10.3 fields from explicitly supplied aggregate values.
using System.Globalization;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One VAT-rate breakdown for an aggregated transaction group.</summary>
public sealed record FrenchAggregateTransaction15TaxSubtotal(decimal VatRate, decimal TaxableAmount, decimal TaxAmount);

/// <summary>Caller-supplied values for one aggregated transaction group; no source amounts are inferred.</summary>
public sealed record FrenchAggregateTransaction15(DateOnly Date, string Currency, string Category,
    decimal TaxExclusiveAmount, decimal TaxAmount, IReadOnlyList<FrenchAggregateTransaction15TaxSubtotal> Subtotals)
{
    /// <summary>Caller-authenticated currency of TaxAmount, independent of TransactionsCurrency. Required for construction.</summary>
    public string? TaxTotalCurrency { get; init; }
    public string? TaxDueDateTypeCode { get; init; }
    public int? TransactionCount { get; init; }
}

/// <summary>Constructs selected flow 10.3 fields without asserting complete reporting coverage.</summary>
public static class FrenchAggregateTransaction15DocumentBuilder
{
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchAggregateTransaction15> transactions, XmlInputLimits? inputLimits = null,
        FrenchExchangeSchemaValidator? schema = null) => Create(envelope, transactions, inputLimits, schema, null);

    /// <summary>Also checks the reported currency against a caller-trusted code list when supplied.</summary>
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchAggregateTransaction15> transactions, XmlInputLimits? inputLimits,
        FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists) =>
        Create(envelope, transactions, inputLimits, schema, codeLists, null);

    /// <summary>Also checks G1.67 when caller-authenticated VAT option evidence is bound to the generated report.</summary>
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchAggregateTransaction15> transactions, XmlInputLimits? inputLimits,
        FrenchExchangeSchemaValidator? schema, French15CodeLists? codeLists, FrenchReportingVatOptionEvidence? vatOptionEvidence)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(transactions);
        var limits = inputLimits ?? new XmlInputLimits();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        if (transactions.Count is 0 or > 10000) throw new InvalidDataException("A bounded nonempty set of aggregate transactions is required.");
        var report = new XElement("TransactionsReport", new XElement("ReportPeriod",
            new XElement("StartDate", Date(envelope.PeriodStart)), new XElement("EndDate", Date(envelope.PeriodEnd))));
        var subtotalCount = 0;
        var taxCurrencies = new Dictionary<int, string>();
        foreach (var group in transactions)
        {
            if (group is null || group.Currency is null || group.Currency.Length != 3 || group.Currency.Any(c => c is < 'A' or > 'Z') ||
                group.Category is not ("TLB1" or "TPS1" or "TNT1" or "TMA1") ||
                group.Subtotals is null || group.Subtotals.Count == 0 || (long)subtotalCount + group.Subtotals.Count > 10000 ||
                group.TransactionCount is < 0 or > 999999999 ||
                group.TaxDueDateTypeCode is not null && (string.IsNullOrWhiteSpace(group.TaxDueDateTypeCode) || group.TaxDueDateTypeCode.Length > 3))
                throw new InvalidDataException("An aggregate transaction has missing or invalid fields.");
            if (group.TaxTotalCurrency is null)
                throw new InvalidDataException("An explicit aggregate VAT-total currency is required (G6.23).");
            taxCurrencies.Add(taxCurrencies.Count, group.TaxTotalCurrency);
            subtotalCount += group.Subtotals.Count;
            var item = new XElement("Transactions", new XElement("Date", Date(group.Date)), new XElement("TransactionsCurrency", group.Currency));
            if (group.TaxDueDateTypeCode is not null) item.Add(new XElement("TaxDueDateTypeCode", group.TaxDueDateTypeCode));
            item.Add(new XElement("CategoryCode", group.Category), new XElement("TaxExclusiveAmount", Amount(group.TaxExclusiveAmount)),
                new XElement("TaxTotal", Amount(group.TaxAmount)));
            if (group.TransactionCount is int count) item.Add(new XElement("TransactionsCount", count.ToString(CultureInfo.InvariantCulture)));
            foreach (var subtotal in group.Subtotals)
            {
                if (subtotal is null || !FrenchReporting15Mapping.IsAllowedReportingVatRate(subtotal.VatRate))
                    throw new InvalidDataException("An aggregate VAT rate is missing or not permitted.");
                item.Add(new XElement("TaxSubtotal", new XElement("TaxPercent", subtotal.VatRate.ToString("0.##", CultureInfo.InvariantCulture)),
                    new XElement("TaxableAmount", Amount(subtotal.TaxableAmount)), new XElement("TaxTotal", Amount(subtotal.TaxAmount))));
            }
            report.Add(item);
        }
        var bytes = FrenchReporting15DocumentBuilder.SerializeBounded(new XElement("Report", FrenchReporting15DocumentBuilder.CreateReportDocument(envelope), report), limits);
        var currencyEvidence = new FrenchReportingTaxCurrencyEvidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), taxCurrencies);
        var taxCurrency = FrenchTransactionReporting15Validator.CheckTaxCurrency(bytes, currencyEvidence);
        if (!taxCurrency.Complete || taxCurrency.Issues.Any(issue => issue.Severity == "error"))
            throw new InvalidDataException("Each aggregate VAT total must be expressed in EUR (G6.23).");
        var timing = FrenchReporting15Supplement.CheckXmlTiming(bytes, envelope.ControlDate);
        var dates = FrenchTransactionReporting15Validator.CheckDates(bytes, envelope.ControlDate);
        var amounts = FrenchTransactionReporting15Validator.Check(bytes);
        var numbers = FrenchTransactionReporting15Validator.CheckNumbers(bytes);
        if (new[] { timing, dates, amounts, numbers }.Any(result => !result.Complete || result.Issues.Any(i => i.Severity == "error")))
            throw new InvalidDataException("The selected aggregate reporting checks did not pass.");
        if (codeLists is not null)
        {
            var currencies = FrenchTransactionReporting15Validator.CheckCurrencies(bytes, codeLists);
            if (!currencies.Complete || currencies.Issues.Any(i => i.Severity == "error"))
                throw new InvalidDataException("The selected aggregate currency list check did not pass.");
        }
        if (vatOptionEvidence is not null)
        {
            var vatOption = FrenchTransactionReporting15Validator.CheckVatOption(bytes, vatOptionEvidence);
            if (!vatOption.Complete || vatOption.Issues.Any(issue => issue.Severity == "error"))
                throw new InvalidDataException("The selected aggregate VAT-on-debits check did not pass.");
        }
        return FrenchReporting15DocumentBuilder.CheckSelectedSchema(bytes, limits, schema) with
        { CodeListDescriptorSha256 = codeLists?.DescriptorSha256 };
    }

    private static string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    private static string Amount(decimal value)
    {
        if (decimal.Round(value, 2) != value) throw new InvalidDataException("An aggregate amount exceeds two decimal places.");
        var text = value.ToString("0.##", CultureInfo.InvariantCulture);
        if (text.Count(char.IsAsciiDigit) > 19) throw new InvalidDataException("An aggregate amount exceeds 19 positions.");
        return text;
    }
}
