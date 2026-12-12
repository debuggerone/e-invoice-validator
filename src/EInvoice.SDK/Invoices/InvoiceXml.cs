using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>Bounded input and embedded supporting-document limits for invoice model reading.</summary>
public sealed record InvoiceReadLimits(int MaxBytes = 40_000_000, long MaxCharacters = 20_000_000,
    int MaxSupportingDocumentBytes = 5_000_000, int MaxSupportingDocumentTotalBytes = 10_000_000)
{
    /// <summary>Maximum XML reader nodes and attributes.</summary>
    public int MaxNodes { get; init; } = 500_000;
    /// <summary>Maximum XML nesting depth.</summary>
    public int MaxDepth { get; init; } = 128;
}

/// <summary>Reads and writes the invoice fields currently represented by the public SDK model.</summary>
public static partial class InvoiceXml
{
    private const long MaxCharacters = 20_000_000;
    private const int MaxSupportingDocumentBytes = 5_000_000;
    private const int MaxSupportingDocumentTotalBytes = 10_000_000;
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace InvoiceNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace CreditNoteNs = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";

}
