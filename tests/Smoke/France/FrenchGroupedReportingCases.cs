using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchGroupedReportingCases
{
    internal static void Run(Action<bool, string> check, FrenchReportingView15 view, FrenchReporting15Envelope envelope, FrenchExchangeSchemaValidator sourceMismatch, FrenchExchangeSchemaValidator targetSchema)
    {
        var source = Encoding.UTF8.GetBytes("""<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:ProfileID>S8</cbc:ProfileID><cbc:ID>GROUP-SOURCE</cbc:ID><cac:InvoiceLine><cbc:ID>1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>GROUP-SOURCE</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference></cac:BillingReference></cac:InvoiceLine><cac:InvoiceLine><cbc:ID>2</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>GROUP-SOURCE</cbc:ID><cbc:DocumentStatusCode>DETAIL</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>1</cbc:ID></cac:BillingReferenceLine></cac:BillingReference></cac:InvoiceLine></Invoice>""");
        var hash = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
        var first = view with { SourceSha256 = hash };
        var second = view with
        {
            InvoiceId = "INV-SECOND", SourceSha256 = hash,
            TaxBreakdowns = view.TaxBreakdowns.Select(t => t with
            {
                ExemptionReason = t.ExemptionReason.Replace("#" + view.InvoiceId + "#", "#INV-SECOND#", StringComparison.Ordinal)
            }).ToArray()
        };
        var envelopes = new Dictionary<string, FrenchReporting15Envelope>
        {
            [first.InvoiceId] = envelope,
            [second.InvoiceId] = envelope with { TransmissionId = "REPORT-2" }
        };
        var context = new FrenchGroupedInvoiceReporting15Context(hash, envelopes)
        {
            HeaderDeliveryByInvoice = new Dictionary<string, bool> { [first.InvoiceId] = true, [second.InvoiceId] = true }
        };
        FrenchGroupedHeaderReferenceCases.Run(check, source, first, second, context);
        var rawWithoutGross = FrenchGroupedInvoiceReporting15.Create(source, context);
        check(!rawWithoutGross.Complete && rawWithoutGross.Documents.Count == 0,
            "Incomplete grouped UBL source conversion produces no documents");
        var mapped = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context);
        if (!mapped.Complete) Console.Error.WriteLine("Grouped reporting fixture: " + System.Text.Json.JsonSerializer.Serialize(mapped.Issues));
        check(mapped.Complete && !mapped.FullCoverageEstablished && mapped.Documents.Count == 2 &&
            mapped.Documents.Select(d => d.InvoiceId).SequenceEqual(new[] { first.InvoiceId, second.InvoiceId }) &&
            mapped.Documents.All(d => d.SourceSha256 == hash && !d.Document.FullCoverageEstablished) &&
            mapped.Issues.Any(issue => issue.Message.Contains("item details and identifiers", StringComparison.Ordinal)) &&
            mapped.Issues.Any(issue => issue.Message.Contains("party address and endpoint", StringComparison.Ordinal)),
            "BR-FR-MVMAP-02 grouped views produce separately enveloped source-bound reporting documents");
        var noReferences = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context with
        { HeaderReferences = new FrenchGroupedHeaderReferenceContext15(hash, new Dictionary<string, bool>()) });
        var inventedReference = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context with
        { HeaderReferences = new FrenchGroupedHeaderReferenceContext15(hash, new Dictionary<string, bool> { [first.InvoiceId] = true }) });
        check(noReferences.Complete && !inventedReference.Complete && inventedReference.Documents.Count == 0,
            "An empty reference allocation is permitted only when no source header reference is claimed");
        var mismatchedTaxTag = FrenchGroupedInvoiceReporting15.CreateFromViews(source,
            [first, second with { TaxBreakdowns = first.TaxBreakdowns }], context);
        check(!mismatchedTaxTag.Complete && mismatchedTaxTag.Documents.Count == 0,
            "A grouped VAT breakdown cannot be reused under another invoice identifier");
        var debitViews = new[] { first with { SourceSyntax = "UBL", VatDueDateCode = null }, second with { SourceSyntax = "UBL", VatDueDateCode = null } };
        var debitFacts = new Dictionary<string, FrenchInvoice15Flow1VatContext>
        {
            [first.InvoiceId] = new(hash, true, true), [second.InvoiceId] = new(hash, false, null)
        };
        var debitReports = FrenchGroupedInvoiceReporting15.CreateFromViews(source, debitViews, context with { VatOnDebitsByInvoice = debitFacts });
        var firstDebitXml = debitReports.Documents.Count == 2 ? System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(debitReports.Documents[0].Document.Xml)) : null;
        var secondDebitXml = debitReports.Documents.Count == 2 ? System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(debitReports.Documents[1].Document.Xml)) : null;
        var missingDebit = FrenchGroupedInvoiceReporting15.CreateFromViews(source, debitViews, context with { VatOnDebitsByInvoice = new Dictionary<string, FrenchInvoice15Flow1VatContext> { [first.InvoiceId] = debitFacts[first.InvoiceId] } });
        var wrongDebitHash = FrenchGroupedInvoiceReporting15.CreateFromViews(source, debitViews, context with { VatOnDebitsByInvoice = new Dictionary<string, FrenchInvoice15Flow1VatContext>(debitFacts) { [first.InvoiceId] = new(new string('0', 64), true, true) } });
        var wrongDebitSyntax = FrenchGroupedInvoiceReporting15.CreateFromViews(source,
            [debitViews[0] with { SourceSyntax = "CII" }, debitViews[1]], context with { VatOnDebitsByInvoice = debitFacts });
        var conflictingDebitViews = new[] { debitViews[0] with { VatDueDateCode = "432" }, debitViews[1] };
        var conflictingDebit = FrenchGroupedInvoiceReporting15.CreateFromViews(source, conflictingDebitViews, context with { VatOnDebitsByInvoice = debitFacts });
        check(debitReports.Complete && (string?)firstDebitXml?.Descendants("TaxDueDateTypeCode").SingleOrDefault() == "3" &&
            !secondDebitXml!.Descendants("TaxDueDateTypeCode").Any() && !missingDebit.Complete && !wrongDebitHash.Complete && !wrongDebitSyntax.Complete && !conflictingDebit.Complete &&
            missingDebit.Documents.Count == 0 && wrongDebitHash.Documents.Count == 0 && conflictingDebit.Documents.Count == 0,
            "Grouped flow 10.1 binds VAT-on-debits facts independently to each source invoice group");
        var schemaOk = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, targetSchema: targetSchema);
        var badSource = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, sourceSchema: sourceMismatch);
        var badTarget = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, targetSchema: sourceMismatch);
        check(schemaOk.Complete && schemaOk.Documents.All(d => d.Document.SelectedSchemaChecked) &&
            !badSource.Complete && badSource.Documents.Count == 0 && !badTarget.Complete && badTarget.Documents.Count == 0,
            "Grouped conversion checks optional source and target schemas and returns no partial documents on failure");
        var matchedSource = CreateSchema(true, "urn:cen.eu:en16931:2017", "S8");
        var wrongProfile = CreateSchema(true, "urn:wrong", "S8");
        var wrongProcess = CreateSchema(true, "urn:cen.eu:en16931:2017", "S9");
        var wrongSyntax = CreateSchema(true, "urn:cen.eu:en16931:2017", "S8", cii: true);
        var boundedTarget = CreateSchema(false, null, null);
        var datedContext = context with { SourceSchemaAssessmentDate = new DateOnly(2026, 12, 31), TargetSchemaAssessmentDate = new DateOnly(2026, 1, 1) };
        var bound = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext, matchedSource, boundedTarget);
        var missingDate = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], context, matchedSource, boundedTarget);
        var badProfile = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext, wrongProfile, boundedTarget);
        var badProcess = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext, wrongProcess, boundedTarget);
        var badSyntax = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext, wrongSyntax, boundedTarget);
        var badSourcePeriod = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext with { SourceSchemaAssessmentDate = new DateOnly(2025, 12, 31) }, matchedSource, boundedTarget);
        var badPeriod = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [first, second], datedContext with { TargetSchemaAssessmentDate = new DateOnly(2027, 1, 1) }, matchedSource, boundedTarget);
        var rawBadProfile = FrenchGroupedInvoiceReporting15.Create(source, datedContext, wrongProfile, boundedTarget);
        var rawBadProcess = FrenchGroupedInvoiceReporting15.Create(source, datedContext, wrongProcess, boundedTarget);
        var rawMissingDate = FrenchGroupedInvoiceReporting15.Create(source, context, matchedSource, boundedTarget);
        check(bound.Complete && bound.SourceSchemaChecked && bound.SourceSchemaDescriptorSha256 == matchedSource.DescriptorSha256 &&
            bound.Documents.Count == 2 && bound.Documents.All(d => d.Document.SelectedSchemaChecked && d.Document.SchemaDescriptorSha256 == boundedTarget.DescriptorSha256) &&
            !missingDate.Complete && !badProfile.Complete && !badProcess.Complete && !badSyntax.Complete && !badSourcePeriod.Complete && !badPeriod.Complete &&
            missingDate.Documents.Count == 0 && badProfile.Documents.Count == 0 && badProcess.Documents.Count == 0 && badSyntax.Documents.Count == 0 && badSourcePeriod.Documents.Count == 0 && badPeriod.Documents.Count == 0 &&
            rawBadProfile.Issues.Any(i => i.Stage == "schema-selection") && rawBadProcess.Issues.Any(i => i.Stage == "schema-selection") && rawMissingDate.Issues.Any(i => i.Stage == "schema-selection"),
            "Grouped conversions bind profile, process and explicit source and target assessment dates");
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
        var adjustedFirst = allocatedViews[0] with { TaxBreakdowns = allocatedViews[0].TaxBreakdowns.Select(tax => tax with { TaxableAmount = 18m }).ToArray() };
        var adjustedAllocations = new Dictionary<string, FrenchGroupedInvoiceAllocation15>
        {
            [first.InvoiceId] = new(true, [new(false, 3m, "S", 20m), new(true, 1m, "S", 20m)]),
            [second.InvoiceId] = new(true, [])
        };
        var adjusted = FrenchGroupedInvoiceReporting15.CreateFromViews(source, [adjustedFirst, allocatedViews[1]], context with { AllocationsByInvoice = adjustedAllocations });
        var adjustedInvoice = adjusted.Documents.Count == 2 ? System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(adjusted.Documents[0].Document.Xml)).Descendants("Invoice").Single() : null;
        var untouchedInvoice = adjusted.Documents.Count == 2 ? System.Xml.Linq.XDocument.Parse(Encoding.UTF8.GetString(adjusted.Documents[1].Document.Xml)).Descendants("Invoice").Single() : null;
        check(adjusted.Complete && (string?)adjustedInvoice?.Element("MonetaryTotal")?.Element("TaxExclusiveAmount") == "18" &&
            (string?)untouchedInvoice?.Element("MonetaryTotal")?.Element("TaxExclusiveAmount") == "20" &&
            adjustedInvoice!.Elements("AllowanceCharge").Select(element => (string?)element.Attribute("ChargeIndicator")).SequenceEqual(new[] { "false", "true" }),
            "Grouped flow 10.1 applies each allocated allowance and charge to that group's tax-exclusive total");
    }
    private static FrenchExchangeSchemaValidator CreateSchema(bool invoice, string? profile, string? process, bool cii = false)
    {
        var root = Directory.CreateDirectory(Path.Combine("var", "tests", "grouped-schema-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var name = invoice ? (cii ? "CrossIndustryInvoice" : "Invoice") : "Report";
            var ns = invoice ? (cii ? "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" : "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") : "";
            var target = invoice ? $" targetNamespace=\"{ns}\"" : "";
            var xsd = Encoding.UTF8.GetBytes($"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"{target}><xs:element name=\"{name}\" type=\"xs:anyType\"/></xs:schema>");
            File.WriteAllBytes(Path.Combine(root, "schema.xsd"), xsd);
            var manifest = new RuleAssetManifest("fixture", "https://example.org", "fixture", [new RuleAsset("schema.xsd", Convert.ToHexString(SHA256.HashData(xsd)))]);
            var definition = new FrenchSchemaPackageDefinition(manifest, "schema.xsd", name, ns, [], [])
            { DocumentIdentifiers = invoice ? [profile!] : null, ProcessIdentifiers = invoice ? [process!] : null,
                ValidFrom = new DateOnly(2026, 1, 1), ValidThrough = new DateOnly(2026, 12, 31) };
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(definition);
            return FrenchExchangeSchemaValidator.Load(root, bytes, Convert.ToHexString(SHA256.HashData(bytes)));
        }
        finally { Directory.Delete(root, true); }
    }

}
