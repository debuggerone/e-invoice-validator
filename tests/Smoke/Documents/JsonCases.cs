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
        var v2 = InvoiceJsonV2.Read(Bytes("""{"version":"2","invoice":{"invoiceNumber":"INV-1","invoiceTypeCode":"380","invoiceLines":[{"id":"1","quantity":2,"netUnitPrice":90,"vatCategoryCode":"S","vatRate":19}]}}"""));
        var ublTarget = InvoiceJsonV2.SelectTarget(v2, InvoiceSyntax.UblInvoice, "profile", "process", calculate: true);
        var ciiTarget = InvoiceJsonV2.SelectTarget(v2, InvoiceSyntax.CrossIndustryInvoice);
        check(ublTarget.Document.Id == "INV-1" && ublTarget.Document.Lines.Single().UnitPrice == 90m &&
            ublTarget.Calculate && ciiTarget.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && !ciiTarget.Calculate,
            "JSON v2 maps business data to explicit targets and leaves calculation opt-in");
        var namedUbl = InvoiceJsonV2.SelectFormat(v2, "xrechnung-ubl");
        var namedCii = InvoiceJsonV2.SelectFormat(v2, "zugferd-en16931");
        var unknownFormatRejected = false;
        try { _ = InvoiceJsonV2.SelectFormat(v2, "unknown"); }
        catch (ArgumentException) { unknownFormatRejected = true; }
        check(namedUbl.Document.Syntax == InvoiceSyntax.UblInvoice &&
            namedUbl.Document.CustomizationId == "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0" &&
            namedUbl.Document.ProcessId == "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0" &&
            namedCii.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            namedCii.Document.CustomizationId == "urn:cen.eu:en16931:2017" && unknownFormatRejected,
            "JSON v2 resolves named profiles without accepting unknown formats");
        var booked = InvoiceJsonV2.Read(Bytes("""{"version":"2","invoice":{"invoiceNumber":"INV-2","invoiceTypeCode":"380","payment":{"meansCode":"30","accountIdentifier":"DE123"},"vatBreakdown":[{"categoryCode":"S","rate":19,"taxableAmount":180,"taxAmount":34.2}],"totals":{"netAmount":180,"vatAmount":34.2,"grossAmount":214.2,"payableAmount":214.2},"invoiceLines":[{"id":"1","quantity":2,"netUnitPrice":90,"netAmount":180,"vatCategoryCode":"S","vatRate":19}]}}"""));
        var bookedTarget = InvoiceJsonV2.SelectTarget(booked, InvoiceSyntax.UblInvoice);
        check(bookedTarget.Document.Totals?.PayableAmount == 214.2m && bookedTarget.Document.TaxSubtotals.Single().TaxAmount == 34.2m &&
            bookedTarget.Document.Payment?.AccountId == "DE123" && bookedTarget.Document.Lines.Single().NetAmount == 180m,
            "JSON v2 preserves supplied invoice amounts and payment information");
        var bookedCalculationRejected = false;
        try { _ = InvoiceJson.PrepareXml(InvoiceJsonV2.SelectTarget(booked, InvoiceSyntax.UblInvoice, calculate: true)); }
        catch (ArgumentException) { bookedCalculationRejected = true; }
        check(bookedCalculationRejected, "JSON v2 calculation does not overwrite supplied booked amounts");
        var adjusted = InvoiceJsonV2.Read(Bytes("""{"version":"2","invoice":{"seller":{"name":"Seller","electronicAddress":"seller@example.org","electronicAddressScheme":"EM","contactEmail":"contact@example.org"},"adjustments":[{"isCharge":false,"amount":5,"reason":"discount","vatCategoryCode":"S","vatRate":19}],"invoiceLines":[{"id":"1","netUnitPrice":90,"grossUnitPrice":100,"priceDiscountAmount":10,"adjustments":[{"isCharge":true,"amount":2,"reason":"surcharge"}]}]}}"""));
        var mappedAdjustment = InvoiceJsonV2.SelectTarget(adjusted, InvoiceSyntax.UblInvoice).Document;
        check(mappedAdjustment.Seller?.EndpointId == "seller@example.org" && mappedAdjustment.Seller.EndpointScheme == "EM" &&
            mappedAdjustment.Seller.ContactEmail == "contact@example.org" && mappedAdjustment.Adjustments.Single().Reason == "discount" &&
            mappedAdjustment.Lines.Single().GrossUnitPrice == 100m && mappedAdjustment.Lines.Single().PriceDiscountAmount == 10m &&
            mappedAdjustment.Lines.Single().Adjustments!.Single().Reason == "surcharge",
            "JSON v2 preserves electronic addresses and invoice and line adjustments");
        var migrationSource = InvoiceJsonV2.SelectFormat(adjusted, "xrechnung-ubl");
        var migration = InvoiceJsonV2.MigrateFromV1(migrationSource);
        var migratedAgain = InvoiceJsonV2.Read(InvoiceJsonV2.Write(migration.Input));
        check(migration.Losses.Count == 0 && migration.Syntax == InvoiceSyntax.UblInvoice &&
            migration.CustomizationId == migrationSource.Document.CustomizationId &&
            migratedAgain.Invoice.InvoiceLines!.Single().GrossUnitPrice == 100m,
            "JSON v1 migration preserves represented values and retains target metadata separately");
        var lossyMigration = InvoiceJsonV2.MigrateFromV1(migrationSource with
        { Document = migrationSource.Document with { ProjectName = "unmapped project" }, Calculate = true });
        check(lossyMigration.Losses.Any(loss => loss.Contains("ProjectName", StringComparison.Ordinal)) &&
            lossyMigration.Losses.Any(loss => loss.StartsWith("/calculate", StringComparison.Ordinal)),
            "JSON v1 migration reports unsupported values and separately selected calculation");
        var attachments = InvoiceJsonV2.Read(Bytes("""{"version":"2","invoice":{"projectReference":"PROJECT-1","delivery":{"name":"Warehouse","locationIdentifier":"123","address":{"city":"Berlin","countryCode":"DE"}},"additionalPreviousInvoices":[{"invoiceNumber":"OLD-2","issueDate":"2026-01-02"}],"supportingDocuments":[{"identifier":"ATT-1","content":"AQID","mimeType":"application/pdf","fileName":"proof.pdf"}]}}"""));
        var mappedAttachments = InvoiceJsonV2.SelectTarget(attachments, InvoiceSyntax.UblInvoice).Document;
        var attachmentMigration = InvoiceJsonV2.MigrateFromV1(InvoiceJsonV2.SelectTarget(attachments, InvoiceSyntax.UblInvoice));
        check(mappedAttachments.ProjectReference == "PROJECT-1" && mappedAttachments.Delivery?.Address?.City == "Berlin" &&
            mappedAttachments.AdditionalInvoiceReferences.Single().Id == "OLD-2" &&
            mappedAttachments.SupportingDocuments.Single().Content!.SequenceEqual(new byte[] { 1, 2, 3 }) &&
            attachmentMigration.Losses.Count == 0,
            "JSON v2 preserves delivery, preceding references and embedded supporting document bytes");
        var v2Rejected = 0;
        foreach (var invalid in new[] {
            """{"version":"2","invoice":{"invoiceNumber":"a","invoiceNumber":"b"}}""",
            """{"version":"2","invoice":{"unknown":true}}""",
            """{"version":"2","invoice":{"invoiceLines":[{"quantity":0.12345678901234567890123456789}]}}"""
        })
        {
            try { _ = InvoiceJsonV2.Read(Bytes(invalid)); }
            catch (JsonException) { v2Rejected++; }
        }
        check(v2Rejected == 3, "JSON v2 rejects duplicate and unknown fields and lossy decimals");
        var envelope = "{\"invoice\":" + Encoding.UTF8.GetString(Input(document)) + ",\"pdf\":\"JVBERg==\"}";
        check(ExistingPdfJson.Read(Bytes(envelope)).Pdf.AsSpan().SequenceEqual("%PDF"u8), "Existing PDF envelope retains the supplied PDF");
        var duplicateEnvelope = false;
        try { _ = ExistingPdfJson.Read(Bytes(envelope.Replace("\"pdf\":\"JVBERg==\"", "\"pdf\":\"JVBERg==\",\"pdf\":\"JVBERg==\"", StringComparison.Ordinal))); }
        catch (JsonException) { duplicateEnvelope = true; }
        check(duplicateEnvelope, "Existing PDF envelope rejects duplicate PDF properties");
        return 24;
    }
}
