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

    public IssuedInvoice Issue(InvoiceDocument businessData, string ruleVersion, string hybridProfile,
        byte[] rgbIccProfile, byte[] trueTypeFont, CultureInfo culture, HybridInvoiceDesign design)
    {
        ArgumentNullException.ThrowIfNull(businessData);
        if (businessData.Syntax != InvoiceSyntax.CrossIndustryInvoice || businessData.TypeCode is not ("380" or "381"))
            throw new ArgumentException("A CII invoice (380) or credit note (381) is required.", nameof(businessData));
        var calculated = InvoiceCalculator.Calculate(businessData);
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
