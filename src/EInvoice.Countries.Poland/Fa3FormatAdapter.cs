// Explicit adapter for hosts using InvoiceFormatRegistry.
using EInvoice.Core;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Poland;

public sealed class Fa3FormatAdapter(Fa3 schema) : IInvoiceFormatAdapter
{
    public string Id => "PL-FA(3)-1-0E";
    public InvoiceReadResult Read(byte[] input) => schema.ToModel(input);
    public byte[] Write(InvoiceDocument document)
    {
        var result = schema.FromModel(document);
        return result.Content ?? throw new InvalidDataException("FA(3) conversion would lose " + string.Join(", ", result.Losses));
    }
}
