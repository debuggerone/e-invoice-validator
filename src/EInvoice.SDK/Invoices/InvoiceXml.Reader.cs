using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    public static InvoiceReadResult Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > MaxBytes)
            return Failure("Invoice XML exceeds the byte limit.");

        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            {
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaxCharacters,
                    MaxCharactersFromEntities = 0,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true
                });
                while (reader.Read())
                {
                    if (reader.Depth > 128)
                        return Failure("Invoice XML nesting exceeds the depth limit.");
                }
            }
            stream.Position = 0;
            using var safeReader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
                MaxCharactersFromEntities = 0
            });
            var root = XDocument.Load(safeReader, LoadOptions.None).Root;
            if (root is null)
                return Failure("Invoice XML has no document element.");
            if (root.Name == InvoiceNs + "Invoice")
                return ReadUbl(root, InvoiceSyntax.UblInvoice);
            if (root.Name == CreditNoteNs + "CreditNote")
                return ReadUbl(root, InvoiceSyntax.UblCreditNote);
            if (root.Name == Rsm + "CrossIndustryInvoice")
                return ReadCii(root);
            return Failure("Unsupported invoice syntax or root element.");
        }
        catch (XmlException ex)
        {
            return Failure("Malformed or unsafe invoice XML: " + ex.Message);
        }
        catch (FormatException ex)
        {
            return Failure("Invalid invoice value: " + ex.Message);
        }
        catch (OverflowException ex)
        {
            return Failure("Invoice value exceeds the supported numeric range: " + ex.Message);
        }
    }

    private static byte[]? DecodeSupportingDocument(XElement? element)
    {
        if (element is null)
            return null;
        var text = RawText(element)!;
        if (text.Length > 7_000_000)
            throw new FormatException("Supporting document base64 exceeds the character limit.");
        var bytes = Convert.FromBase64String(text);
        if (bytes.Length > MaxSupportingDocumentBytes)
            throw new FormatException("Supporting document exceeds the byte limit.");
        return bytes;
    }

    private static void ValidateReadSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        try
        {
            ValidateSupportingDocuments(documents);
        }
        catch (ArgumentException ex) { throw new FormatException(ex.Message, ex); }
    }

}
