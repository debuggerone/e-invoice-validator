// Checks the shared invoice JSON contract and loss-checked preparation.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Documents;

internal static class JsonCases
{
    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    internal static byte[] Input(InvoiceDocument document, bool calculate = false)
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter());
        return JsonSerializer.SerializeToUtf8Bytes(new InvoiceJsonInput("1", document, calculate), options);
    }

    internal static InvoiceDocument Document() => InvoiceXml.Read(Bytes(Cases.UblInvoice)).Document! with { TypeCode = "380" };

    public static int Run(Action<bool, string> check)
    {
        var document = Document();
        var input = InvoiceJson.Read(Input(document));
        check(InvoiceJson.Read(InvoiceJson.Write(input)).Document.Totals?.PayableAmount == 23.80m,
            "SDK serializes and reads the versioned JSON contract without altering amounts");
        var xml = InvoiceJson.PrepareXml(input);
        var replay = InvoiceXml.Read(xml).Document;
        check(replay is { Lines: [{ NetAmount: 20.00m }], Totals.PayableAmount: 23.80m },
            "JSON issuance retains booked amounts");
        var jsonBytes = Input(document);
        var canonicalJson = InvoiceJson.Write(input);
        var outputJson = InvoiceJson.Write(input, canonicalJson.Length);
        var jsonOutputRejected = false;
        try { _ = InvoiceJson.Write(input, canonicalJson.Length - 1); }
        catch (JsonException) { jsonOutputRejected = true; }
        var jsonLimitRejected = false;
        try { _ = InvoiceJson.Read(jsonBytes, jsonBytes.Length - 1); }
        catch (JsonException) { jsonLimitRejected = true; }
        var boundedInput = InvoiceJson.Read(jsonBytes, jsonBytes.Length);
        var boundedLimits = new InvoiceReadLimits(100_000, 100_000, 2, 2);
        var withAttachment = boundedInput with { Document = boundedInput.Document with
        { SupportingDocuments = [new("attachment", null, null, [1, 2], "application/octet-stream", "attachment.bin")] } };
        var boundedXml = InvoiceJson.PrepareXml(withAttachment, boundedLimits);
        var exactOutput = InvoiceXml.Write(withAttachment.Document, boundedLimits with { MaxBytes = boundedXml.Length });
        var outputLimitRejected = false;
        try { _ = InvoiceXml.Write(withAttachment.Document, boundedLimits with { MaxBytes = boundedXml.Length - 1 }); }
        catch (InvalidDataException) { outputLimitRejected = true; }
        var attachmentLimitRejected = false;
        try { _ = InvoiceJson.PrepareXml(withAttachment, boundedLimits with { MaxSupportingDocumentBytes = 1 }); }
        catch (ArgumentException) { attachmentLimitRejected = true; }
        var sameSyntax = InvoiceConverter.Convert(boundedXml, InvoiceSyntax.UblInvoice, false, boundedLimits);
        var smallerInput = InvoiceConverter.Convert(boundedXml, InvoiceSyntax.UblInvoice, false, boundedLimits with { MaxBytes = boundedXml.Length - 1 });
        check(jsonLimitRejected && jsonOutputRejected && outputJson.AsSpan().SequenceEqual(canonicalJson) && outputLimitRejected && attachmentLimitRejected && exactOutput.Length == boundedXml.Length &&
            sameSyntax.Succeeded && !smallerInput.Succeeded && InvoiceXml.Read(boundedXml, boundedLimits).Document?.SupportingDocuments.Single().Content?.Length == 2,
            "Explicit JSON, XML and attachment budgets enforce exact boundaries through preparation and conversion");
        check(InvoiceJson.Read(Bytes("{\"version\":\"1\",\"document\":{\"syntax\":\"UblCreditNote\",\"typeCode\":\"381\"}}"))
            .Document.TypeCode == "381", "JSON contract accepts a credit note");
        var credit = document with { Syntax = InvoiceSyntax.UblCreditNote, TypeCode = "381" };
        var creditXml = InvoiceJson.PrepareXml(InvoiceJson.Read(Input(credit)));
        var creditRead = InvoiceXml.Read(creditXml);
        check(creditRead.Succeeded && creditRead.Document is { Syntax: InvoiceSyntax.UblCreditNote, TypeCode: "381",
                Lines: [{ NetAmount: 20.00m }], Totals.PayableAmount: 23.80m },
            "JSON preparation preserves the credit note type and booked amounts in UBL XML");
        void Reject(string json, string name)
        {
            var rejected = false;
            try { _ = InvoiceJson.Read(Bytes(json)); }
            catch (JsonException) { rejected = true; }
            check(rejected, name);
        }
        Reject("{\"version\":\"1\",\"version\":\"1\",\"document\":{}}", "JSON rejects duplicate keys");
        Reject("{\"version\":\"2\",\"document\":{\"syntax\":\"UblInvoice\",\"typeCode\":\"380\"}}", "JSON rejects unknown versions");
        check(InvoiceJson.Read(Bytes("{\"version\":\"1\",\"document\":{\"syntax\":\"UblInvoice\",\"typeCode\":\"384\"}}"))
            .Document.TypeCode == "384", "JSON preserves corrective invoice type for profile validation");
        check(InvoiceJson.Read(Bytes("{\"version\":\"1\",\"document\":{\"syntax\":\"UblCreditNote\",\"typeCode\":\"261\"}}"))
            .Document.TypeCode == "261", "JSON preserves alternative credit type for profile validation");
        Reject("{\"version\":\"1\",\"document\":{\"syntax\":\"UblInvoice\",\"typeCode\":\"38X\"}}", "JSON rejects malformed document type");
        Reject("{\"version\":\"1\",\"document\":{\"syntax\":\"UblInvoice\",\"typeCode\":\"380\",\"unknown\":true}}", "JSON rejects unknown fields");
        Reject("{\"version\":\"1\",\"document\":{\"syntax\":\"UblInvoice\",\"typeCode\":\"380\",\"taxAccountingAmount\":0.12345678901234567890123456789}}", "JSON rejects decimal rounding");
        var conflict = false;
        try { _ = InvoiceJson.PrepareXml(InvoiceJson.Read(Input(document, calculate: true))); }
        catch (ArgumentException) { conflict = true; }
        check(conflict, "Calculation cannot replace supplied booked amounts");
        var calculatedCii = new InvoiceDocument
        {
            Syntax = InvoiceSyntax.CrossIndustryInvoice, CustomizationId = "urn:cen.eu:en16931:2017", TypeCode = "380", Id = "CALC-1",
            IssueDate = new DateOnly(2026, 12, 1), CurrencyCode = "EUR",
            Lines = [new InvoiceLine("1", "Consulting", 2m, "HUR", 90m, null, "S", 19m, "VAT")]
        };
        var calculatedCiiXml = InvoiceJson.PrepareXml(new InvoiceJsonInput("1", calculatedCii, true));
        var calculatedCiiRead = InvoiceXml.Read(calculatedCiiXml).Document;
        check(calculatedCiiRead?.Totals?.PayableAmount == 214.20m && calculatedCiiRead.TaxSubtotals.Single().TaxAmount == 34.20m,
            "Calculated CII JSON survives tax-breakdown roundtrip with exact amounts");
        var differentTaxPoint = new InvoiceTaxSubtotal("S", 19m, 180m, 34.20m, "VAT")
        { HasIndividualTaxPoint = true, TaxPointDate = new DateOnly(2026, 12, 2) };
        check(InvoiceConverter.CompareModel(calculatedCii with { TaxSubtotals = [differentTaxPoint] },
                calculatedCii with { TaxSubtotals = [differentTaxPoint with { TaxPointDate = new DateOnly(2026, 12, 3) }] }).Count > 0,
            "Different individual tax points remain visible as a loss");
        var envelope = "{\"invoice\":" + Encoding.UTF8.GetString(Input(document)) + ",\"pdf\":\"JVBERg==\"}";
        check(ExistingPdfJson.Read(Bytes(envelope)).Pdf.AsSpan().SequenceEqual("%PDF"u8), "Existing PDF envelope retains the supplied PDF");
        var duplicateEnvelope = false;
        try { _ = ExistingPdfJson.Read(Bytes(envelope.Replace("\"pdf\":\"JVBERg==\"", "\"pdf\":\"JVBERg==\",\"pdf\":\"JVBERg==\"", StringComparison.Ordinal))); }
        catch (JsonException) { duplicateEnvelope = true; }
        check(duplicateEnvelope, "Existing PDF envelope rejects duplicate PDF properties");
        return 17 + CheckBilledHours(calculatedCii, check);
    }

    private static int CheckBilledHours(InvoiceDocument template, Action<bool, string> check)
    {
        var count = 0;
        foreach (var syntax in new[] { InvoiceSyntax.CrossIndustryInvoice, InvoiceSyntax.UblInvoice, InvoiceSyntax.UblCreditNote })
        {
            foreach (var (hours, net) in new[] { (1.5m, 135m), (1.125m, 101.25m), (0.333333m, 30m), (0.0005m, 0.05m) })
            {
                var invoice = template with
                {
                    Syntax = syntax,
                    TypeCode = syntax == InvoiceSyntax.UblCreditNote ? "381" : "380",
                    Lines = [template.Lines.Single() with { Quantity = hours }]
                };
                var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(Input(invoice, calculate: true)));
                var line = InvoiceXml.Read(xml).Document!.Lines.Single();
                check(line.Quantity == hours && line.UnitCode == "HUR" && line.NetAmount == net,
                    $"{syntax} preserves {hours} billed hours and rounds only the line amount");
                count++;
            }
        }

        var excessive = template with { Lines = [template.Lines.Single() with { Quantity = 0.3333333m }] };
        var rejected = false;
        try { _ = InvoiceCalculator.Calculate(excessive); }
        catch (ArgumentException) { rejected = true; }
        check(rejected, "Calculation rejects a seventh significant decimal place without rounding hours");
        return count + 1;
    }
}
