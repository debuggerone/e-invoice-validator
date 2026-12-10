// Builds a selected-field French reporting document using explicit transmission context.

using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Caller-supplied transmission and declarant information for flow 10.1.</summary>
public sealed record FrenchReporting15Envelope(string TransmissionId, string TransmissionType, DateTime CreatedAtParis,
    string SenderId, string SenderScheme, string SenderName, string SenderRole,
    string IssuerSiren, string IssuerName, string IssuerRole, DateOnly PeriodStart, DateOnly PeriodEnd,
    DateOnly ControlDate, string? PreviousTransmissionId = null, string? PreviousTransmissionType = null);

/// <summary>Selected-field document output; full reporting conformance is not established.</summary>
public sealed record FrenchReporting15Document(byte[] Xml)
{
    public bool FullCoverageEstablished => false;
}

/// <summary>Combines mapped invoice fragments with caller-supplied flow 10.1 envelope fields.</summary>
public static class FrenchReporting15DocumentBuilder
{
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope, IReadOnlyList<FrenchReportingView15> invoices)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(invoices);
        if (invoices.Count is 0 or > 10_000 || invoices.Any(x => x is null) || envelope.CreatedAtParis.Kind != DateTimeKind.Unspecified ||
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
        var transactionReport = new XElement("TransactionsReport", new XElement("ReportPeriod",
            new XElement("StartDate", Date(envelope.PeriodStart)), new XElement("EndDate", Date(envelope.PeriodEnd))));
        var fields = 0L;
        foreach (var invoice in invoices)
        {
            fields += (long)invoice.Details.Count + invoice.TaxBreakdowns.Count + invoice.Notes.Count;
            if (fields > 100_000) throw new InvalidDataException("Too many reporting fields.");
            transactionReport.Add(FrenchReporting15InvoiceFragment.Create(invoice));
        }
        var root = new XElement("Report", reportDocument, transactionReport);
        using var buffer = new MemoryStream();
        using var limited = new LimitedOutput(buffer, 40_000_000);
        using (var writer = XmlWriter.Create(limited, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false }))
            root.Save(writer);
        var bytes = buffer.ToArray();
        var timing = FrenchReporting15Supplement.CheckXmlTiming(bytes, envelope.ControlDate);
        if (!timing.Complete || timing.Issues.Count != 0) throw new InvalidDataException("Reporting period or timestamp is invalid.");
        return new(bytes);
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
