using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchGroupedReportingCases
{
    internal static void Run(Action<bool, string> check, FrenchReportingView15 view, FrenchReporting15Envelope envelope, FrenchExchangeSchemaValidator sourceMismatch, FrenchExchangeSchemaValidator targetSchema)
    {
        var source = Encoding.UTF8.GetBytes("""<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ProfileID>S8</cbc:ProfileID></Invoice>""");
        var hash = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
        var first = view with { SourceSha256 = hash };
        var second = view with { InvoiceId = "INV-SECOND", SourceSha256 = hash };
        var envelopes = new Dictionary<string, FrenchReporting15Envelope>
        {
            [first.InvoiceId] = envelope,
            [second.InvoiceId] = envelope with { TransmissionId = "REPORT-2" }
        };
        var context = new FrenchGroupedInvoiceReporting15Context(hash, envelopes);
        var rawWithoutGross = FrenchGroupedInvoiceReporting15.Create(source, context);
        check(!rawWithoutGross.Complete && rawWithoutGross.Documents.Count == 0,
            "Grouped UBL source conversion requires authenticated group gross amounts");
        var mapped = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context);
        check(mapped.Complete && !mapped.FullCoverageEstablished && mapped.Documents.Count == 2 &&
            mapped.Documents.Select(d => d.InvoiceId).SequenceEqual(new[] { first.InvoiceId, second.InvoiceId }) &&
            mapped.Documents.All(d => d.SourceSha256 == hash && !d.Document.FullCoverageEstablished),
            "Grouped views produce separately enveloped source-bound reporting documents");
        var schemaOk = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, targetSchema: targetSchema);
        var badSource = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, sourceSchema: sourceMismatch);
        var badTarget = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, targetSchema: sourceMismatch);
        check(schemaOk.Complete && schemaOk.Documents.All(d => d.Document.SelectedSchemaChecked) &&
            !badSource.Complete && badSource.Documents.Count == 0 && !badTarget.Complete && badTarget.Documents.Count == 0,
            "Grouped conversion checks optional source and target schemas and returns no partial documents on failure");
        var wrongHash = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context with { SourceSha256 = new string('0', 64) });
        var missingEnvelope = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context with { EnvelopesByInvoice = new Dictionary<string, FrenchReporting15Envelope> { [first.InvoiceId] = envelope } });
        var duplicateEnvelope = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context with { EnvelopesByInvoice = new Dictionary<string, FrenchReporting15Envelope> { [first.InvoiceId] = envelope, [second.InvoiceId] = envelope } });
        check(!wrongHash.Complete && wrongHash.Documents.Count == 0 && !missingEnvelope.Complete && !duplicateEnvelope.Complete,
            "Grouped reports require the exact source and distinct complete envelopes");
        var allocatedViews = new[] { first with { HasUnallocatedSourceHeaderData = true }, second with { HasUnallocatedSourceHeaderData = true } };
        var none = FrenchGroupedInvoiceReporting15.CreateFromViews(source, allocatedViews, context);
        var allocations = new Dictionary<string, FrenchGroupedInvoiceAllocation15>
        {
            [first.InvoiceId] = new(true, []), [second.InvoiceId] = new(true, [])
        };
        var resolved = FrenchGroupedInvoiceReporting15.CreateFromViews(source, allocatedViews, context with { AllocationsByInvoice = allocations });
        check(!none.Complete && none.Documents.Count == 0 && resolved.Complete && resolved.Documents.Count == 2,
            "Grouped header allocation must be explicitly supplied for every affected group");
    }
}
