using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private sealed class InvoiceReadBudget(InvoiceReadLimits limits)
    {
        public InvoiceReadLimits Limits { get; } = limits;
        public long SupportingBytes { get; set; }
    }
    private static readonly AsyncLocal<InvoiceReadBudget?> CurrentReadBudget = new();

    public static InvoiceReadResult Read(byte[] xml) => Read(xml, new InvoiceReadLimits());

    /// <summary>Reads an invoice under explicit bounded XML and supporting-document limits.</summary>
    public static InvoiceReadResult Read(byte[] xml, InvoiceReadLimits limits)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(limits);
        ValidateLimits(limits);
        if (xml.Length > limits.MaxBytes)
            return Failure("Invoice XML exceeds the byte limit.");

        var previousBudget = CurrentReadBudget.Value;
        CurrentReadBudget.Value = new InvoiceReadBudget(limits);
        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            {
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = limits.MaxCharacters,
                    MaxCharactersFromEntities = 0,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true
                });
                long nodes = 0;
                while (reader.Read())
                {
                    if (reader.Depth > limits.MaxDepth)
                        return Failure("Invoice XML nesting exceeds the depth limit.");
                    nodes += 1L + reader.AttributeCount;
                    if (nodes > limits.MaxNodes)
                        return Failure("Invoice XML node count exceeds the limit.");
                }
            }
            stream.Position = 0;
            using var safeReader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = limits.MaxCharacters,
                MaxCharactersFromEntities = 0,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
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
        finally { CurrentReadBudget.Value = previousBudget; }
    }

    private static void ValidateLimits(InvoiceReadLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes ||
            limits.MaxSupportingDocumentBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxSupportingDocumentTotalBytes is < 1 or > XmlInputLimits.HardMaxBytes ||
            limits.MaxSupportingDocumentBytes > limits.MaxSupportingDocumentTotalBytes ||
            limits.MaxNodes is < 1 or > XmlInputLimits.HardMaxNodes || limits.MaxDepth is < 1 or > XmlInputLimits.HardMaxDepth)
            throw new ArgumentOutOfRangeException(nameof(limits));
    }

    private static byte[]? DecodeSupportingDocument(XElement? element)
    {
        if (element is null)
            return null;
        var text = RawText(element)!;
        var budget = CurrentReadBudget.Value ?? throw new InvalidOperationException("Missing invoice read budget.");
        var remaining = budget.Limits.MaxSupportingDocumentTotalBytes - budget.SupportingBytes;
        var maximum = Math.Min((long)budget.Limits.MaxSupportingDocumentBytes, remaining);
        var maximumText = Math.Max(((maximum + 2) / 3) * 4, maximum * 7 / 5);
        if (maximum < 0 || text.Length > maximumText)
            throw new FormatException("Supporting document base64 exceeds the character limit.");
        var bytes = Convert.FromBase64String(text);
        if (bytes.Length > maximum)
            throw new FormatException("Supporting document exceeds the byte limit.");
        budget.SupportingBytes += bytes.Length;
        return bytes;
    }

    private static void ValidateReadSupportingDocuments(IReadOnlyList<InvoiceSupportingDocument> documents)
    {
        var limits = CurrentReadBudget.Value?.Limits ?? throw new InvalidOperationException("Missing invoice read budget.");
        long total = 0;
        foreach (var doc in documents)
        {
            if (doc is null || new[] { doc.Id, doc.Description, doc.Uri, doc.MimeType, doc.FileName }.Any(x => x?.Length > 4096))
                throw new FormatException("Invalid supporting document fields.");
            if (doc.Content is { } content && (content.Length > limits.MaxSupportingDocumentBytes ||
                (total += content.Length) > limits.MaxSupportingDocumentTotalBytes))
                throw new FormatException("Supporting documents exceed the byte limit.");
        }
    }

}
