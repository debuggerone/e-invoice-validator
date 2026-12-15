using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchOrdinaryReportingCases
{
    internal static void Run(Action<bool, string> check, FrenchReporting15Envelope envelope, FrenchExchangeSchemaValidator sourceMismatch, FrenchExchangeSchemaValidator targetSchema)
    {
        var expectedPrice = XElement.Parse("<Price><PriceAmount>10</PriceAmount><AllowanceChargeBaseAmount>12</AllowanceChargeBaseAmount></Price>");
        var equivalentPrice = XElement.Parse("<Price><PriceAmount>10.00</PriceAmount><AllowanceChargeBaseAmount>12.000</AllowanceChargeBaseAmount></Price>");
        var differentPrice = XElement.Parse("<Price><PriceAmount>10.01</PriceAmount><AllowanceChargeBaseAmount>12</AllowanceChargeBaseAmount></Price>");
        var roundedPrice = XElement.Parse("<Price><PriceAmount>10.0000000000000000000000000001</PriceAmount><AllowanceChargeBaseAmount>12</AllowanceChargeBaseAmount></Price>");
        check(FrenchReporting14VatConstruction.PriceMatches(equivalentPrice, expectedPrice) &&
            !FrenchReporting14VatConstruction.PriceMatches(differentPrice, expectedPrice) &&
            !FrenchReporting14VatConstruction.PriceMatches(roundedPrice, expectedPrice),
            "French 1.4 prices compare decimal values exactly without accepting rounded values");
        check(FrenchReporting14VatConstruction.TryExactUnitPrice(10m, 2m, out var netUnit) && netUnit == 5m &&
            FrenchReporting14VatConstruction.TryExactUnitPrice(24m, 4m, out var grossUnit) && grossUnit == 6m &&
            !FrenchReporting14VatConstruction.TryExactUnitPrice(1m, 3m, out _) &&
            !FrenchReporting14VatConstruction.TryExactUnitPrice(10m, 0m, out _),
            "French 1.4 net and gross unit prices use their own exact bases without rounding");
        var seller = new InvoiceParty("Seller", VatId: "FR123", CountryCode: "FR", CompanyId: "123456789", CompanyScheme: "0002");
        var buyer = new InvoiceParty("Buyer", VatId: "FR987", CountryCode: "FR", CompanyId: "987654321", CompanyScheme: "0002");
        var context = new FrenchOrdinaryInvoiceReporting15Context(envelope, VatExemptionDescriptions: new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" });
        foreach (var syntax in new[] { InvoiceSyntax.UblInvoice, InvoiceSyntax.CrossIndustryInvoice })
        {
            var invoice = new InvoiceDocument
            {
                Syntax = syntax, CustomizationId = "urn:cen.eu:en16931:2017", Id = "INV-1", IssueDate = new DateOnly(2026, 12, 5), ProcessId = "S1", TypeCode = "380", CurrencyCode = "EUR",
                Seller = seller, Buyer = buyer, Note = "#AAB#Legal note", NoteSubjectCode = "AAB",
                Lines = [new InvoiceLine("1", "Consulting", 1m, "C62", 100m, 100m, "E", 0m, "VAT")],
                TaxSubtotals = [new InvoiceTaxSubtotal("E", 0m, 100m, 0m, "VAT", "VATEX-TEST")],
                Totals = new InvoiceTotals(100m, 100m, 0m, 100m, null, null, null, null, 100m)
            };
            var bytes = InvoiceXml.Write(invoice);
            var vatProjection = FrenchReporting14VatProjection.Create(bytes);
            var projectedVat = vatProjection.TaxSubTotals.Count == 1 ? XElement.Parse(vatProjection.TaxSubTotals[0]) : null;
            check(vatProjection.Complete && (string?)projectedVat?.Element("TaxableAmount") == "100" &&
                (string?)projectedVat?.Element("TaxAmount") == "0" &&
                (string?)projectedVat?.Element("TaxCategory")?.Element("Code") == "E" &&
                (string?)projectedVat?.Element("TaxCategory")?.Element("Percent") == "0" &&
                (string?)projectedVat?.Element("TaxCategory")?.Element("TaxExemptionReasonCode") == "VATEX-TEST",
                "French 1.4 transaction VAT projection preserves the source breakdown");
            if (syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                var taxPointInvoice = invoice with
                {
                    TaxSubtotals = [invoice.TaxSubtotals[0] with { TaxPointDate = new DateOnly(2026, 12, 4), HasIndividualTaxPoint = true }]
                };
                var taxPointProjection = FrenchReporting14VatProjection.Create(InvoiceXml.Write(taxPointInvoice));
                check(!taxPointProjection.Complete && taxPointProjection.TaxSubTotals.Count == 0 &&
                    taxPointProjection.UnmappedTaxPoints.Any(point => point.SourceIndex == 0 && point.Date == new DateOnly(2026, 12, 4)),
                    "French 1.4 reports retain a tax point that has no transaction breakdown field");
            }
            FrenchFlow1PriceAdjustmentCases.Run(check, invoice);
            FrenchOrdinaryPriceAdjustmentCases.Run(check, invoice, context);
            FrenchOrdinaryMapCoverageCases.Run(check, invoice, context);
            if (syntax == InvoiceSyntax.UblInvoice) FrenchGroupedUnitPreservationCases.Run(check, invoice, envelope);
            var output = FrenchOrdinaryInvoiceReporting15.Create(bytes, context);
            var report = output.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(output.Document.Xml));
            check(output.Complete && output.Document is { FullCoverageEstablished: false } &&
                (string?)report?.Descendants("TaxExemptionReason").SingleOrDefault() == "Verified exemption" &&
                (string?)report?.Descendants("IncludedNote").SingleOrDefault()?.Element("Content") == "Legal note" &&
                (string?)report?.Descendants("Line").SingleOrDefault()?.Element("Price")?.Element("AllowanceChargeBaseAmount") == "100",
                "BR-FR-MAP-22 ordinary UBL and CII invoices map source VATEX, notes and gross fallback into 10.1");
            var atLimit = new string('A', 254) + "📄";
            foreach (var (name, valid) in new[] { (atLimit, true), (atLimit + "X", false) })
            {
                var changed = invoice with { Lines = [invoice.Lines[0] with { Description = name }] };
                var projection = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(changed), context);
                check(valid ? projection.Complete && projection.Document is not null &&
                    XDocument.Parse(Encoding.UTF8.GetString(projection.Document.Xml)).Descendants("Product").Single().Element("Name")?.Value == name :
                    !projection.Complete && projection.Document is null && projection.Issues.Any(i => i.Message.Contains("BR-FR-MAP-17")),
                    $"{syntax} product name survives reporting exactly or fails without partial output (fits = {valid})");
            }
            var longNote = invoice with { Note = "#AAB#" + new string('N', 1025) };
            var noteResult = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(longNote), context);
            check(!noteResult.Complete && noteResult.Document is null && noteResult.Issues.Any(i => i.Message.Contains("BR-FR-MAP-18")),
                $"{syntax} report rejects a note that would be truncated");
            var product = invoice with { Lines = [invoice.Lines[0] with { SellerItemId = "ITEM-PRIVATE" }] };
            var productResult = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(product), context);
            check(!productResult.Complete && productResult.Document is null &&
                productResult.Issues.Any(i => i.Rule == "BR-FR-MAP-13" && !i.Message.Contains("ITEM-PRIVATE", StringComparison.Ordinal)),
                $"BR-FR-MAP-13 reports an unrepresentable {syntax} product identifier without disclosing it");
            var foreignSeller = seller with { VatId = "DE123456789", CountryCode = "DE" };
            var foreignInvoice = invoice with { Seller = foreignSeller };
            var foreignMapped = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(foreignInvoice), context with { SellerIdScheme = "0223" });
            var foreignReport = foreignMapped.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(foreignMapped.Document.Xml));
            var foreignId = foreignReport?.Descendants("Seller").SingleOrDefault()?.Element("CompanyId");
            check(foreignMapped.Complete && (string?)foreignId == "DE123456789" && (string?)foreignId?.Attribute("schemeId") == "0223",
                "A selected EU VAT reporting identifier is independent of the source legal identifier scheme");
            var debitFacts = new FrenchInvoice15Flow1VatContext(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), true, true);
            var debitResult = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatOnDebits = debitFacts });
            var debitXml = debitResult.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(debitResult.Document.Xml));
            var unboundDebit = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatOnDebits = debitFacts with { InputSha256 = new string('0', 64) } });
            var unknownDebit = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatOnDebits = debitFacts with { SellerOptedVatOnDebits = null } });
            var notService = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatOnDebits = debitFacts with { IsServiceSupply = false, SellerOptedVatOnDebits = null } });
            var conflictingDebitBytes = InvoiceXml.Write(invoice with { TaxPointDateCode = "432" });
            var conflictingDebit = FrenchOrdinaryInvoiceReporting15.Create(conflictingDebitBytes, context with
            {
                VatOnDebits = debitFacts with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(conflictingDebitBytes)) }
            });
            check(debitResult.Complete && (string?)debitXml?.Descendants("TaxDueDateTypeCode").SingleOrDefault() == "3" &&
                !unboundDebit.Complete && !unknownDebit.Complete && !conflictingDebit.Complete && notService.Complete,
                "Ordinary flow 10.1 maps authenticated source-bound service and debit-election facts");
            if (syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                FrenchGroupedCiiVatBuyerCases.Run(check, invoice, envelope);
                FrenchFlow1PriceBaseCases.Run(check, invoice);
                var nativeSource = Encoding.UTF8.GetString(bytes);
                var nativeRoot = XDocument.Parse(nativeSource);
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
                var issue = nativeRoot.Descendants(ram + "IssueDateTime").Single().Element(udt + "DateTimeString")!;
                issue.ReplaceWith(new XElement(udt + "DateTime", "2026-12-05T00:00:00+14:00"));
                var nativeResult = FrenchOrdinaryInvoiceReporting15.Create(Encoding.UTF8.GetBytes(nativeRoot.ToString(SaveOptions.DisableFormatting)), context);
                var nativeReport = nativeResult.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(nativeResult.Document.Xml));
                check(nativeResult.Complete && (string?)nativeReport?.Descendants("IssueDate").FirstOrDefault() == "20261205",
                    "Ordinary CII reporting maps a native issue date-time using its stated calendar date");
            }
            var withDelivery = invoice with
            {
                TaxRepresentative = new InvoiceTaxRepresentative("Representative", "FRREP", null),
                Delivery = new InvoiceDelivery(null, null, null, new InvoicePostalAddress("Street", "Second", "Third", "Paris", "75001", null, "FR"))
            };
            var mappedDelivery = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(withDelivery), context);
            var deliveryXml = mappedDelivery.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(mappedDelivery.Document.Xml));
            var representative = deliveryXml?.Descendants("SellerTaxRepresentative").SingleOrDefault()?.Element("TaxRegistrationId");
            check(mappedDelivery.Complete && (string?)representative == "FRREP" &&
                (string?)representative?.Attribute("schemeId") == (syntax == InvoiceSyntax.CrossIndustryInvoice ? "VA" : "VAT") &&
                (string?)deliveryXml?.Descendants("Delivery").SingleOrDefault()?.Element("Location")?.Element("LineThree") == "Third",
                "BR-FR-MAP-10 tax representative scheme and third delivery address line are preserved");
            if (syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                var priceLine = new InvoiceLine("1", "Consulting", 2m, "C62", 50m, 100m, "E", 0m, "VAT", PriceBaseQuantity: 1m, PriceBaseUnitCode: "C62")
                { GrossUnitPrice = 120m, PriceDiscountAmount = 20m, HasSeparateGrossPriceBase = true, GrossPriceBaseQuantity = 2m, GrossPriceBaseUnitCode = "C62" };
                var priced = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with { Lines = [priceLine] }), context);
                var price = priced.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(priced.Document.Xml)).Descendants("Price").SingleOrDefault();
                check(priced.Complete && (string?)price?.Element("PriceAmount") == "50" &&
                    (string?)price?.Element("AllowanceChargeBaseAmount") == "60" && (string?)price?.Element("AllowanceChargeAmount") == "10",
                    "Separate gross and net price bases are converted to unit prices without precision loss");
                XNamespace r = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace a = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                var extended = invoice with { CustomizationId = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended" };
                var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(extended)));
                var lineDelivery = source.Root!.Element(r + "SupplyChainTradeTransaction")!.Element(a + "IncludedSupplyChainTradeLineItem")!.Element(a + "SpecifiedLineTradeDelivery")!;
                lineDelivery.Add(new XElement(a + "ShipToTradeParty", new XElement(a + "Name", "Site"),
                    new XElement(a + "GlobalID", new XAttribute("schemeID", "0088"), "123"),
                    new XElement(a + "PostalTradeAddress", new XElement(a + "CountryID", "FR"))));
                XNamespace q = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
                var lineSettlement = source.Root!.Element(r + "SupplyChainTradeTransaction")!.Element(a + "IncludedSupplyChainTradeLineItem")!.Element(a + "SpecifiedLineTradeSettlement")!;
                lineSettlement.Add(new XElement(a + "InvoiceReferencedDocument", new XElement(a + "IssuerAssignedID", "OLD-1"),
                    new XElement(a + "FormattedIssueDateTime", new XElement(q + "DateTimeString", new XAttribute("format", "102"), "20261001"))));
                var sourceBytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
                var extendedResult = FrenchOrdinaryInvoiceReporting15.Create(sourceBytes, context);
                var extendedReport = extendedResult.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(extendedResult.Document.Xml));
                check(extendedResult.Complete && (string?)extendedReport?.Descendants("Line").SingleOrDefault()?.Element("Delivery")?.Element("Location")?.Element("LineOne") == "-" &&
                    !extendedReport!.Descendants("Delivery").Elements("ID").Any() &&
                    (string?)extendedReport.Descendants("Line").Single().Element("ReferencedDocument")?.Element("ID") == "OLD-1" &&
                    (string?)extendedReport.Descendants("Line").Single().Element("ReferencedDocument")?.Element("IssueDate") == "20261001",
                    "Known CII line delivery and invoice reference extensions are mapped without the global location ID");
                lineDelivery.Element(a + "ShipToTradeParty")!.Add(new XElement(a + "UnmappedField", "keep"));
                var unknownResult = FrenchOrdinaryInvoiceReporting15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), context);
                check(!unknownResult.Complete && unknownResult.Document is null, "Unknown line-delivery extension data remains incomplete");
            }
            var matchingSchema = CreateSchema(syntax);
            var schemaMapped = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { SourceSchemaAssessmentDate = new DateOnly(2026, 12, 5) }, matchingSchema, targetSchema);
            var wrongDate = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { SourceSchemaAssessmentDate = new DateOnly(2027, 1, 1) }, matchingSchema, targetSchema);
            var missingDate = FrenchOrdinaryInvoiceReporting15.Create(bytes, context, matchingSchema, targetSchema);
            var firstDay = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { SourceSchemaAssessmentDate = new DateOnly(2026, 1, 1) }, matchingSchema, targetSchema);
            var lastDay = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { SourceSchemaAssessmentDate = new DateOnly(2026, 12, 31) }, matchingSchema, targetSchema);
            var beforePeriod = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { SourceSchemaAssessmentDate = new DateOnly(2025, 12, 31) }, matchingSchema, targetSchema);
            var changedProfile = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with { CustomizationId = "urn:other" }), context with { SourceSchemaAssessmentDate = new DateOnly(2026, 12, 5) }, matchingSchema, targetSchema);
            var changedProcess = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with { ProcessId = "S2" }), context with { SourceSchemaAssessmentDate = new DateOnly(2026, 12, 5) }, matchingSchema, targetSchema);
            check(firstDay.Complete && lastDay.Complete && !beforePeriod.Complete && !wrongDate.Complete && !missingDate.Complete && !changedProfile.Complete && !changedProcess.Complete &&
                !wrongDate.SourceSchemaChecked && !missingDate.SourceSchemaChecked && !changedProfile.SourceSchemaChecked && !changedProcess.SourceSchemaChecked,
                "Ordinary invoice schema requires its exact profile, process and caller assessment date");
            var schemaRejected = FrenchOrdinaryInvoiceReporting15.Create(bytes, context, sourceMismatch, null);
            var badTarget = FrenchOrdinaryInvoiceReporting15.Create(bytes, context, null, sourceMismatch);
            check(schemaMapped.Complete && schemaMapped.SourceSchemaChecked && schemaMapped.SourceSchemaDescriptorSha256 == matchingSchema.DescriptorSha256 && schemaMapped.Document?.SelectedSchemaChecked == true &&
                !schemaRejected.Complete && !schemaRejected.SourceSchemaChecked && schemaRejected.Document is null &&
                !badTarget.Complete && badTarget.Document is null,
                "Selected source and target schemas assess the exact input and output and fail closed");
            if (syntax == InvoiceSyntax.UblInvoice)
            {
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                var source = XDocument.Parse(Encoding.UTF8.GetString(bytes));
                var sourceLine = source.Root!.Element(cac + "InvoiceLine")!;
                var info = new XElement(sourceLine);
                info.Element(cbc + "ID")!.Value = "INFO-2";
                info.Element(cac + "Item")!.AddBeforeSelf(new XElement(cac + "BillingReference",
                    new XElement(cac + "InvoiceDocumentReference", new XElement(cbc + "ID", "INV-1"),
                        new XElement(cbc + "DocumentStatusCode", "INFORMATION"))));
                var withInfo = new XDocument(source);
                withInfo.Root!.Add(info);
                var filtered = FrenchInvoice15Flow1Builder.Create(Encoding.UTF8.GetBytes(withInfo.ToString(SaveOptions.DisableFormatting)),
                    new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" });
                var flowLines = XDocument.Parse(Encoding.UTF8.GetString(filtered.Xml)).Descendants(cac + "InvoiceLine");
                check(flowLines.Select(l => (string?)l.Element(cbc + "ID")).SequenceEqual(["1"]),
                    "BR-FR-MAP-24 excludes information lines while retaining ordinary invoice lines");
                sourceLine.Add(new XElement(cac + "Delivery", new XElement(cac + "DeliveryLocation",
                    new XElement(cbc + "ID", new XAttribute("schemeID", "0088"), "123"),
                    new XElement(cac + "Address", new XElement(cac + "Country", new XElement(cbc + "IdentificationCode", "FR"))))));
                sourceLine.Add(new XElement(cac + "BillingReference", new XElement(cac + "InvoiceDocumentReference",
                    new XElement(cbc + "ID", "OLD-1"), new XElement(cbc + "IssueDate", "2026-10-01"))));
                var mapped = FrenchOrdinaryInvoiceReporting15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), context);
                var mappedXml = mapped.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(mapped.Document.Xml));
                var outputLine = mappedXml?.Descendants("Line").SingleOrDefault();
                check(mapped.Complete && (string?)outputLine?.Element("Delivery")?.Element("Location")?.Element("LineOne") == "-" &&
                    (string?)outputLine?.Element("ReferencedDocument")?.Element("ID") == "OLD-1" &&
                    (string?)outputLine?.Element("ReferencedDocument")?.Element("IssueDate") == "20261001",
                    "BR-FR-MAP-11 UBL line delivery and prior invoice reference are mapped without the global location ID");
                sourceLine.Element(cac + "Delivery")!.Add(new XElement(cbc + "ActualDeliveryDate", "2026-12-01"));
                var unknown = FrenchOrdinaryInvoiceReporting15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), context);
                check(!unknown.Complete && unknown.Document is null, "Unmapped UBL line delivery data remains incomplete");
            }
            var withoutDescriptions = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatExemptionDescriptions = null });
            var withoutContext = FrenchOrdinaryInvoiceReporting15.Create(bytes, null);
            check(!withoutDescriptions.Complete && withoutDescriptions.Document is null && !withoutContext.Complete,
                "Ordinary reporting stays incomplete without authenticated VATEX descriptions or envelope context");
            var ambiguous = InvoiceXml.Write(invoice with { Seller = seller with { CompanyScheme = null } });
            var missingScheme = FrenchOrdinaryInvoiceReporting15.Create(ambiguous, context);
            var suppliedScheme = FrenchOrdinaryInvoiceReporting15.Create(ambiguous, context with { SellerIdScheme = "0002" });
            check(!missingScheme.Complete && suppliedScheme.Complete,
                "Ordinary reporting requires the exact source legal identifier scheme when omitted");
        }
    }
    private static FrenchExchangeSchemaValidator CreateSchema(InvoiceSyntax syntax)
    {
        var root = Directory.CreateDirectory(Path.Combine("var", "tests", "ordinary-schema-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var cii = syntax == InvoiceSyntax.CrossIndustryInvoice;
            var name = cii ? "CrossIndustryInvoice" : "Invoice";
            var ns = cii ? "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" : "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
            var xsd = Encoding.UTF8.GetBytes($"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{ns}\"><xs:element name=\"{name}\" type=\"xs:anyType\"/></xs:schema>");
            File.WriteAllBytes(Path.Combine(root, "schema.xsd"), xsd);
            var manifest = new RuleAssetManifest("fixture", "https://example.org", "fixture", [new RuleAsset("schema.xsd", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xsd)))]);
            var definition = new FrenchSchemaPackageDefinition(manifest, "schema.xsd", name, ns, [], [])
            { DocumentIdentifiers = ["urn:cen.eu:en16931:2017"], ProcessIdentifiers = ["S1"], ValidFrom = new DateOnly(2026, 1, 1), ValidThrough = new DateOnly(2026, 12, 31) };
            var descriptor = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(definition);
            return FrenchExchangeSchemaValidator.Load(root, descriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(descriptor)));
        }
        finally { Directory.Delete(root, true); }
    }

}
