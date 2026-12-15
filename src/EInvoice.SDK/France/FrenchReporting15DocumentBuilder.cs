// Builds a selected-field French reporting document using explicit transmission context.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-supplied transmission and declarant information for French flow 10 reporting.</summary>
public sealed record FrenchReporting15Envelope(string TransmissionId, string TransmissionType, DateTime CreatedAtParis,
    string SenderId, string SenderScheme, string SenderName, string SenderRole,
    string IssuerSiren, string IssuerName, string IssuerRole, DateOnly PeriodStart, DateOnly PeriodEnd,
    DateOnly ControlDate, string? PreviousTransmissionId = null, string? PreviousTransmissionType = null);

/// <summary>Selected-field document output; full reporting conformance is not established.</summary>
public sealed record FrenchReporting15Document(byte[] Xml)
{
    public bool FullCoverageEstablished => false;
    /// <summary>SHA-256 of the bytes at creation, before any caller modification.</summary>
    public string OutputSha256 { get; } = Convert.ToHexString(SHA256.HashData(Xml)).ToLowerInvariant();
    /// <summary>Whether the exact output was checked against the caller-selected trusted schema.</summary>
    public bool SelectedSchemaChecked { get; init; }
    /// <summary>Identity of the authenticated schema descriptor, when available.</summary>
    public string? SchemaDescriptorSha256 { get; init; }
    /// <summary>Identity of the trusted code-list descriptor used for the selected output checks, when supplied.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CodeListDescriptorSha256 { get; init; }
}

/// <summary>Combines mapped invoice fragments with caller-supplied flow 10.1 envelope fields.</summary>
public static class FrenchReporting15DocumentBuilder
{
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope, IReadOnlyList<FrenchReportingView15> invoices) =>
        Create(envelope, invoices, new XmlInputLimits());

    /// <summary>Builds a reporting document with explicit bounded output and XML limits.</summary>
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope, IReadOnlyList<FrenchReportingView15> invoices, XmlInputLimits inputLimits) =>
        Create(envelope, invoices, inputLimits, schema: null);

    /// <summary>Builds the report and optionally checks the exact output against the selected trusted schema.</summary>
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope, IReadOnlyList<FrenchReportingView15> invoices,
        XmlInputLimits inputLimits, FrenchExchangeSchemaValidator? schema)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(invoices);
        ArgumentNullException.ThrowIfNull(inputLimits);
        using var limitScope = FrenchBoundedXml.UseLimits(inputLimits);
        if (invoices.Count is 0 or > 10_000 || invoices.Any(x => x is null))
            throw new InvalidDataException("Reporting invoice data is incomplete or ambiguous.");
        var reportDocument = CreateReportDocument(envelope);
        var transactionReport = new XElement("TransactionsReport", new XElement("ReportPeriod",
            new XElement("StartDate", Date(envelope.PeriodStart)), new XElement("EndDate", Date(envelope.PeriodEnd))));
        var fields = 0L;
        var reportingIdentities = new HashSet<(string SellerScheme, string SellerId, int InvoiceYear, string InvoiceId)>();
        foreach (var invoice in invoices)
        {
            if (invoice?.Seller is null || invoice.IssueDate is null || invoice.DocumentAdjustments is null) throw new InvalidDataException("A reporting invoice, seller and issue date are required.");
            var identity = (invoice.Seller.IdScheme ?? "", invoice.Seller.Id, invoice.IssueDate.Value.Year, FrenchReporting15Mapping.MapInvoiceId(invoice.InvoiceId));
            if (!reportingIdentities.Add(identity)) throw new InvalidDataException("Reporting invoice identifiers collide after mapping for the same seller and year.");
            fields += (long)invoice.Details.Count + invoice.TaxBreakdowns.Count + invoice.Notes.Count + invoice.DocumentAdjustments.Count;
            if (fields > 100_000) throw new InvalidDataException("Too many reporting fields.");
            transactionReport.Add(FrenchReporting15InvoiceFragment.Create(invoice, rejectTruncation: true));
        }
        var bytes = SerializeBounded(new XElement("Report", reportDocument, transactionReport), inputLimits);
        var timing = FrenchReporting15Supplement.CheckXmlTiming(bytes, envelope.ControlDate);
        if (!timing.Complete || timing.Issues.Count != 0) throw new InvalidDataException("Reporting period or timestamp is invalid.");
        var dates = FrenchTransactionReporting15Validator.CheckDates(bytes, envelope.ControlDate);
        if (!dates.Complete || dates.Issues.Any(i => i.Severity == "error")) throw new InvalidDataException("A reporting transaction date is invalid.");
        var references = FrenchTransactionReporting15Validator.CheckReferences(bytes);
        if (!references.Complete || references.Issues.Any(i => i.Severity == "error")) throw new InvalidDataException("A reporting invoice reference is missing or ambiguous.");
        var mandatory = FrenchTransactionReporting15Validator.CheckMandatoryFields(bytes, envelope.ControlDate);
        if (!mandatory.Complete || mandatory.Issues.Any(i => i.Severity == "error")) throw new InvalidDataException("A mandatory reporting invoice field is missing or ambiguous.");
        return CheckSelectedSchema(bytes, inputLimits, schema);
    }

    internal static XElement CreateReportDocument(FrenchReporting15Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.CreatedAtParis.Kind != DateTimeKind.Unspecified ||
            string.IsNullOrWhiteSpace(envelope.SenderName) || string.IsNullOrWhiteSpace(envelope.IssuerName) ||
            envelope.IssuerSiren is null || envelope.IssuerSiren.Length != 9 || envelope.IssuerSiren.Any(c => c is < '0' or > '9') ||
            envelope.IssuerRole is not ("BY" or "SE") ||
            (envelope.PreviousTransmissionId is null) != (envelope.PreviousTransmissionType is null) ||
            (envelope.PreviousTransmissionId is not null && string.IsNullOrWhiteSpace(envelope.PreviousTransmissionId)) ||
            (envelope.TransmissionId?.StartsWith("PAPPF_", StringComparison.Ordinal) == true && envelope.PreviousTransmissionId is not null))
            throw new InvalidDataException("Reporting envelope data is incomplete or ambiguous.");
        var selected = FrenchReporting15Supplement.Check(new(envelope.TransmissionId, envelope.TransmissionType,
            envelope.PreviousTransmissionType, envelope.SenderScheme, envelope.SenderId, envelope.SenderRole));
        if (!selected.Complete || selected.Issues.Count != 0) throw new InvalidDataException("Reporting transmission context is invalid.");
        var reportDocument = new XElement("ReportDocument", new XElement("Id", envelope.TransmissionId),
            new XElement("IssueDateTime", new XElement("DateTimeString", envelope.CreatedAtParis.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture))),
            new XElement("TypeCode", envelope.TransmissionType));
        if (envelope.PreviousTransmissionId is not null)
            reportDocument.Add(new XElement("References", new XElement("ReportId", new XAttribute("schemeId", envelope.PreviousTransmissionType!), envelope.PreviousTransmissionId)));
        reportDocument.Add(
            new XElement("Sender", new XElement("Id", new XAttribute("schemeId", envelope.SenderScheme), envelope.SenderId),
                new XElement("Name", envelope.SenderName), new XElement("RoleCode", envelope.SenderRole)),
            new XElement("Issuer", new XElement("Id", new XAttribute("schemeId", "0002"), envelope.IssuerSiren),
                new XElement("Name", envelope.IssuerName), new XElement("RoleCode", envelope.IssuerRole)));
        return reportDocument;
    }

    internal static byte[] SerializeBounded(XElement root, XmlInputLimits inputLimits)
    {
        using var buffer = new MemoryStream();
        using var limited = new LimitedOutput(buffer, inputLimits.MaxBytes);
        using (var writer = XmlWriter.Create(limited, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false }))
            root.Save(writer);
        return buffer.ToArray();
    }

    internal static FrenchReporting15Document CheckSelectedSchema(byte[] bytes, XmlInputLimits limits, FrenchExchangeSchemaValidator? schema)
    {
        if (schema is not null)
        {
            var result = schema.CheckReporting(bytes, limits);
            if (!result.Complete || !result.SchemaConformant)
                throw new InvalidDataException("The reporting document did not pass the selected schema.");
        }
        return new(bytes) { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256 };
    }

    private static string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private sealed class LimitedOutput(Stream destination, long limit) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => destination.Length;
        public override long Position { get => destination.Position; set => throw new NotSupportedException(); }
        public override void Flush() => destination.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > limit - destination.Length) throw new InvalidDataException("Reporting document exceeds the output limit.");
            destination.Write(buffer, offset, count);
        }
    }
}
