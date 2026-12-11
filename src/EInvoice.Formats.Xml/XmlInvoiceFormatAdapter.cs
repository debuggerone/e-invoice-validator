using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Core;

/// <summary>Adapts the existing UBL invoice, UBL credit note, and CII implementations.</summary>
public sealed class XmlInvoiceFormatAdapter : IInvoiceFormatAdapter
{
    private readonly InvoiceSyntax syntax;
    public string Id { get; }

    public XmlInvoiceFormatAdapter(string id, InvoiceSyntax syntax)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128) throw new ArgumentException("A format identifier is required.", nameof(id));
        if (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice))
            throw new ArgumentOutOfRangeException(nameof(syntax));
        Id = id;
        this.syntax = syntax;
    }

    public InvoiceReadResult Read(byte[] input)
    {
        var result = InvoiceXml.Read(input);
        return result.Document is not null && result.Document.Syntax != syntax
            ? new(null, result.UnsupportedPaths, result.Issues.Append(new Issue("format", "error", "The document does not match the selected format.")).ToArray())
            : result;
    }

    public byte[] Write(InvoiceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Syntax != syntax) throw new ArgumentException("The document does not match the selected format.", nameof(document));
        return InvoiceXml.Write(document);
    }
}
