// Coordinates calculation, trusted validation and hybrid invoice generation.

using System.Globalization;
using EInvoice.SDK.Hybrid;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public sealed record IssuedInvoice(InvoiceDocument Document, byte[]? Xml, byte[]? Pdf,
    Result Validation, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Pdf is not null && Validation.IsValid && Issues.Count == 0;
}

/// <summary>Calculates a CII invoice or credit note, validates it and embeds the same XML in a checked PDF.</summary>
public sealed class InvoiceIssuer
{
    private readonly ValidatedInvoiceWriter invoiceWriter;
    private readonly HybridInvoiceGenerator generator;

    public InvoiceIssuer(EInvoiceSdk sdk, HybridInvoiceGenerator generator)
    {
        invoiceWriter = new ValidatedInvoiceWriter(sdk);
        this.generator = generator ?? throw new ArgumentNullException(nameof(generator));
    }

    /// <summary>
    /// Completes issuance from exact XML validated by the caller's trusted validation boundary.
    /// The generator's writer must independently bind its validation delegate to these bytes.
    /// No amounts are calculated or replaced.
    /// </summary>
    public static HybridInvoiceWriteResult IssueValidated(byte[] xml, Result validation, HybridInvoiceGenerator generator,
        string hybridProfile, byte[] rgbIccProfile, byte[] trueTypeFont, CultureInfo culture, HybridInvoiceDesign design)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(validation);
        ArgumentNullException.ThrowIfNull(generator);
        if (!validation.IsValid)
            return new(null, validation.Issues.Count > 0 ? validation.Issues : [new Issue("validation", "error", "Invoice validation was incomplete.")]);
        return generator.CreateFromXml(xml, rgbIccProfile, trueTypeFont, hybridProfile, culture, design);
    }

    public IssuedInvoice Issue(InvoiceDocument businessData, string ruleVersion, string hybridProfile,
        byte[] rgbIccProfile, byte[] trueTypeFont, CultureInfo culture, HybridInvoiceDesign design)
    {
        ArgumentNullException.ThrowIfNull(businessData);
        if (businessData.Syntax != InvoiceSyntax.CrossIndustryInvoice || businessData.TypeCode is null || businessData.TypeCode.Length != 3 || !businessData.TypeCode.All(char.IsAsciiDigit))
            throw new ArgumentException("A CII document with a three-digit document type is required.", nameof(businessData));
        var calculated = InvoiceCalculator.Calculate(businessData);
        for (var i = 0; i < businessData.Lines.Count; i++)
            if (businessData.Lines[i].NetAmount is decimal supplied && calculated.Lines[i].NetAmount != supplied)
                throw new ArgumentException("Calculation would replace a supplied line amount.", nameof(businessData));
        foreach (var tax in businessData.TaxSubtotals)
        {
            var computed = calculated.TaxSubtotals.Single(x => x.CategoryCode == tax.CategoryCode && x.Percent == tax.Percent &&
                (x.TaxSchemeCode ?? "VAT") == (string.IsNullOrWhiteSpace(tax.TaxSchemeCode) ? "VAT" : tax.TaxSchemeCode));
            if (tax.TaxableAmount is decimal taxable && taxable != computed.TaxableAmount ||
                tax.TaxAmount is decimal amount && amount != computed.TaxAmount)
                throw new ArgumentException("Calculation would replace a supplied tax amount.", nameof(businessData));
        }
        if (businessData.Totals is { } original && calculated.Totals is { } totals &&
            (original.LineExtensionAmount is decimal line && line != totals.LineExtensionAmount ||
             original.TaxExclusiveAmount is decimal net && net != totals.TaxExclusiveAmount ||
             original.TaxAmount is decimal taxTotal && taxTotal != totals.TaxAmount ||
             original.TaxInclusiveAmount is decimal gross && gross != totals.TaxInclusiveAmount ||
             original.AllowanceTotalAmount is decimal allowance && allowance != totals.AllowanceTotalAmount ||
             original.ChargeTotalAmount is decimal charge && charge != totals.ChargeTotalAmount ||
             original.PayableAmount is decimal payable && payable != totals.PayableAmount))
            throw new ArgumentException("Calculation would replace supplied invoice totals.", nameof(businessData));
        var written = invoiceWriter.Write(calculated, ruleVersion);
        if (!written.Succeeded || written.Xml is null)
            return new(calculated, null, null, written.Validation, written.Validation.Issues);
        var parsed = InvoiceXml.Read(written.Xml);
        if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0)
            return new(calculated, null, null, written.Validation, [new Issue("serialization", "error", "Generated XML cannot be represented without loss.")]);
        var losses = InvoiceConverter.CompareModel(calculated, parsed.Document);
        if (losses.Count != 0)
            return new(calculated, null, null, written.Validation, [new Issue("serialization", "error", "Serialization changed modeled fields: " + string.Join(", ", losses))]);
        var hybrid = generator.CreateFromXml(written.Xml, rgbIccProfile, trueTypeFont, hybridProfile, culture, design);
        if (!hybrid.Succeeded || hybrid.Pdf is null)
            return new(calculated, null, null, written.Validation, hybrid.Issues);
        return new(calculated, written.Xml, hybrid.Pdf, written.Validation, []);
    }
}
