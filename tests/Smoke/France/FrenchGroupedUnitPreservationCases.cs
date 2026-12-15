using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;

namespace SmokeCases.France;

internal static class FrenchGroupedUnitPreservationCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice, FrenchReporting15Envelope envelope)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var inputLine = new InvoiceLine("2", "Consulting", 2m, "C62", 100m, 100m, "E", 0m, "VAT", PriceBaseQuantity: 2m, PriceBaseUnitCode: "C62");
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with { ProcessId = "S8", Lines = [inputLine] })));
        var root = source.Root!;
        root.Element(cbc + "IssueDate")!.AddAfterSelf(new XElement(cbc + "IssueTime", "10:15:30"));
        var detail = root.Element(cac + "InvoiceLine")!;
        var group = new XElement(detail);
        group.Element(cbc + "ID")!.Value = "1";
        detail.Element(cbc + "LineExtensionAmount")!.AddAfterSelf(new XElement(cbc + "TaxPointDate", "2026-12-04"),
            new XElement(cbc + "AccountingCost", "Cost"), new XElement(cbc + "FreeOfChargeIndicator", "false"));
        var category = root.Descendants(cac + "TaxSubtotal").Single().Element(cac + "TaxCategory")!;
        category.Elements(cbc + "TaxExemptionReasonCode").Remove();
        category.Element(cac + "TaxScheme")!.AddBeforeSelf(new XElement(cbc + "TaxExemptionReason", "#INV-1#"));
        var seller = root.Element(cac + "AccountingSupplierParty")!.Element(cac + "Party")!;
        foreach (var (line, subtype) in new[] { (group, "GROUP"), (detail, "DETAIL") })
        {
            var item = line.Element(cac + "Item")!;
            item.Add(new XElement(cac + "ManufacturerParty", seller.Attributes(), seller.Nodes()));
            var document = new XElement(cac + "InvoiceDocumentReference", new XElement(cbc + "ID", "INV-1"), new XElement(cbc + "DocumentStatusCode", subtype));
            var billing = new XElement(cac + "BillingReference", document);
            if (subtype == "DETAIL") billing.Add(new XElement(cac + "BillingReferenceLine", new XElement(cbc + "ID", "1")));
            item.AddBeforeSelf(billing);
            foreach (var (scheme, value) in new[] { ("AFL", "INV-1"), ("AVV", "S1") })
                item.AddBeforeSelf(new XElement(cac + "DocumentReference", new XElement(cbc + "ID", new XAttribute("schemeID", scheme), value), new XElement(cbc + "DocumentTypeCode", "130")));
        }
        detail.Element(cbc + "AccountingCost")!.AddBeforeSelf(new XElement(cbc + "AccountingCostCode", new XAttribute("listID", "internal"), "C1"));
        detail.Element(cbc + "FreeOfChargeIndicator")!.AddBeforeSelf(new XElement(cbc + "PaymentPurposeCode", "SUPP"));
        detail.Element(cac + "BillingReference")!.AddBeforeSelf(
            new XElement(cac + "DespatchLineReference", new XElement(cbc + "ID", "D-1"),
                new XElement(cac + "DocumentReference", new XElement(cbc + "ID", "DESPATCH-1"))),
            new XElement(cac + "ReceiptLineReference", new XElement(cbc + "ID", "R-1"),
                new XElement(cac + "DocumentReference", new XElement(cbc + "ID", "RECEIPT-1"))));
        group.Element(cac + "Item")!.AddBeforeSelf(new XElement(cac + "TaxTotal", new XElement(cbc + "TaxAmount", new XAttribute("currencyID", "EUR"), "0")));
        detail.AddBeforeSelf(group);
        var bytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        var units = FrenchGroupedUnitInvoiceBuilder15.Create(bytes, new Dictionary<string, string> { ["1"] = "100" });
        var explicitUnits = FrenchGroupedMappingResultBuilder15.CreateUnits(bytes, ublGroupGrossAmounts: new Dictionary<string, string> { ["1"] = "100" });
        check(explicitUnits.Complete && !explicitUnits.FullCoverageEstablished && explicitUnits.Issues.Count == 0 &&
            explicitUnits.Documents.Single().SourceSha256 == units.Single().SourceSha256,
            "BR-FR-MVMAP-01 grouped unit mapping reports selected completion and source identity");
        var malformed = Encoding.UTF8.GetBytes("<invalid>");
        var failedUnits = FrenchGroupedMappingResultBuilder15.CreateUnits(malformed);
        var failedFlow = FrenchGroupedMappingResultBuilder15.CreateFlow1(malformed);
        check(!failedUnits.Complete && failedUnits.Documents.Count == 0 && failedUnits.Issues.Count > 0 &&
            !failedFlow.Complete && failedFlow.Documents.Count == 0 && failedFlow.Issues.Count > 0,
            "Grouped mapping failures return issues and no partial documents");
        var additionalSource = new XDocument(source);
        var additionalRoot = additionalSource.Root!;
        additionalRoot.Element(cbc + "DocumentCurrencyCode")!.AddAfterSelf(
            new XElement(cbc + "PricingCurrencyCode", "USD"), new XElement(cbc + "PaymentCurrencyCode", "GBP"),
            new XElement(cbc + "PaymentAlternativeCurrencyCode", "CHF"), new XElement(cbc + "AccountingCostCode", "COST-1"));
        var rateNames = new[] { "TaxExchangeRate", "PricingExchangeRate", "PaymentExchangeRate", "PaymentAlternativeExchangeRate" };
        additionalRoot.Element(cac + "TaxTotal")!.AddBeforeSelf(rateNames.Select(name => new XElement(cac + name,
            new XElement(cbc + "SourceCurrencyCode", "EUR"), new XElement(cbc + "TargetCurrencyCode", "USD"), new XElement(cbc + "CalculationRate", "1.1"))));
        var additionalBytes = Encoding.UTF8.GetBytes(additionalSource.ToString(SaveOptions.DisableFormatting));
        var additionalContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(additionalBytes)), new Dictionary<string, bool>())
        { AdditionalUblHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var additionalUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(additionalBytes, additionalContext, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var additionalOutput = XDocument.Parse(Encoding.UTF8.GetString(additionalUnit.Xml)).Root!;
        var scalarNames = new[] { "PricingCurrencyCode", "PaymentCurrencyCode", "PaymentAlternativeCurrencyCode", "AccountingCostCode" };
        check(scalarNames.All(name => XNode.DeepEquals(additionalRoot.Element(cbc + name), additionalOutput.Element(cbc + name))) &&
            rateNames.All(name => XNode.DeepEquals(additionalRoot.Element(cac + name), additionalOutput.Element(cac + name))) &&
            additionalOutput.Elements().Where(e => rateNames.Contains(e.Name.LocalName)).Select(e => e.Name.LocalName).SequenceEqual(rateNames),
            "Grouped UBL unit preserves allocated currencies, accounting code and exchange rates");
        check(!FrenchGroupedMappingResultBuilder15.CreateUnits(additionalBytes, ublGroupGrossAmounts: new Dictionary<string, string> { ["1"] = "100" }).Complete,
            "Grouped UBL header fields require allocation");
        var omittedAdditional = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(additionalBytes, additionalContext with
        { AdditionalUblHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }, new Dictionary<string, string> { ["1"] = "100" }).Single();
        check(!XDocument.Parse(Encoding.UTF8.GetString(omittedAdditional.Xml)).Descendants(cac + "TaxExchangeRate").Any(),
            "Grouped UBL header allocation can exclude the fields");
        var partySource = new XDocument(source);
        var partyRoot = partySource.Root!;
        partyRoot.Element(cbc + "ProfileID")!.AddAfterSelf(new XElement(cbc + "ProfileExecutionID", "PROCESS-1"));
        partyRoot.Element(cac + "AccountingSupplierParty")!.AddBeforeSelf(
            new XElement(cac + "StatementDocumentReference", new XElement(cbc + "ID", "STATEMENT-1")),
            new XElement(cac + "StatementDocumentReference", new XElement(cbc + "ID", "STATEMENT-2")));
        partyRoot.Element(cac + "AccountingCustomerParty")!.AddAfterSelf(
            new XElement(cac + "BuyerCustomerParty", new XElement(cac + "Party", new XElement(cac + "PartyName", new XElement(cbc + "Name", "Buyer")))),
            new XElement(cac + "SellerSupplierParty", new XElement(cac + "Party", new XElement(cac + "PartyName", new XElement(cbc + "Name", "Seller")))));
        partyRoot.Element(cac + "TaxTotal")!.AddBeforeSelf(new XElement(cac + "DeliveryTerms", new XElement(cbc + "ID", "DAP")));
        var partyBytes = Encoding.UTF8.GetBytes(partySource.ToString(SaveOptions.DisableFormatting));
        var partyContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(partyBytes)), new Dictionary<string, bool>())
        { AdditionalUblPartyFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var partyUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(partyBytes, partyContext, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var partyOutput = XDocument.Parse(Encoding.UTF8.GetString(partyUnit.Xml)).Root!;
        var partyNames = new[] { cbc + "ProfileExecutionID", cac + "StatementDocumentReference", cac + "BuyerCustomerParty", cac + "SellerSupplierParty", cac + "DeliveryTerms" };
        check(partyNames.All(name => partyRoot.Elements(name).Count() == partyOutput.Elements(name).Count() &&
            partyRoot.Elements(name).Zip(partyOutput.Elements(name), XNode.DeepEquals).All(equal => equal)) &&
            partyOutput.Elements(cac + "StatementDocumentReference").Count() == 2,
            "Grouped UBL unit preserves allocated process, statement, party and delivery fields");
        check(!FrenchGroupedMappingResultBuilder15.CreateUnits(partyBytes, ublGroupGrossAmounts: new Dictionary<string, string> { ["1"] = "100" }).Complete,
            "Grouped UBL party fields require allocation");
        var omittedParty = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(partyBytes, partyContext with
        { AdditionalUblPartyFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }, new Dictionary<string, string> { ["1"] = "100" }).Single();
        check(!XDocument.Parse(Encoding.UTF8.GetString(omittedParty.Xml)).Descendants(cac + "BuyerCustomerParty").Any(),
            "Grouped UBL party allocation can exclude the fields");
        var lineFieldsSource = new XDocument(source);
        var lineFieldsDetail = lineFieldsSource.Descendants(cac + "InvoiceLine").Single(item => (string?)item.Element(cbc + "ID") == "2");
        lineFieldsDetail.Element(cbc + "ID")!.AddAfterSelf(new XElement(cbc + "UUID", "LINE-UUID"));
        lineFieldsDetail.Element(cac + "Item")!.AddBeforeSelf(
            new XElement(cac + "PricingReference", new XElement(cac + "AlternativeConditionPrice", new XElement(cbc + "PriceAmount", new XAttribute("currencyID", "EUR"), "100"))),
            new XElement(cac + "OriginatorParty", new XElement(cac + "PartyName", new XElement(cbc + "Name", "Originator"))),
            new XElement(cac + "PaymentTerms", new XElement(cbc + "Note", "Terms")));
        lineFieldsDetail.Element(cac + "Price")!.AddAfterSelf(new XElement(cac + "DeliveryTerms", new XElement(cbc + "ID", "DAP")));
        var lineFieldsBytes = Encoding.UTF8.GetBytes(lineFieldsSource.ToString(SaveOptions.DisableFormatting));
        var lineFieldsUnit = FrenchGroupedUnitInvoiceBuilder15.Create(lineFieldsBytes, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var lineFieldsOutput = XDocument.Parse(Encoding.UTF8.GetString(lineFieldsUnit.Xml)).Descendants(cac + "InvoiceLine").Single();
        var lineFieldNames = new[] { cbc + "UUID", cac + "PricingReference", cac + "OriginatorParty", cac + "PaymentTerms", cac + "DeliveryTerms" };
        check(lineFieldNames.All(name => XNode.DeepEquals(lineFieldsDetail.Element(name), lineFieldsOutput.Element(name))) &&
            lineFieldsOutput.Elements().Where(e => lineFieldNames.Contains(e.Name)).Select(e => e.Name).SequenceEqual(lineFieldNames),
            "Grouped UBL detail retains additional line fields in schema order");
        var periodSource = new XDocument(source);
        var periodRoot = periodSource.Root!;
        periodRoot.Elements(cac + "InvoicePeriod").Remove();
        periodRoot.Elements().First(element => element.Name.Namespace == cac).AddBeforeSelf(new XElement(cac + "InvoicePeriod",
            new XElement(cbc + "StartDate", "2026-01-01"), new XElement(cbc + "EndDate", "2026-01-31"),
            new XElement(cbc + "Description", "January services")));
        var periodBytes = Encoding.UTF8.GetBytes(periodSource.ToString(SaveOptions.DisableFormatting));
        var periodContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(periodBytes)), new Dictionary<string, bool>())
        { UblInvoicePeriodsByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var periodUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(periodBytes, periodContext, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var periodOutput = XDocument.Parse(Encoding.UTF8.GetString(periodUnit.Xml)).Root!;
        check(XNode.DeepEquals(periodRoot.Element(cac + "InvoicePeriod"), periodOutput.Element(cac + "InvoicePeriod")),
            "Grouped UBL unit preserves the allocated complete header period");
        var excludedPeriod = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(periodBytes, periodContext with
        { UblInvoicePeriodsByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }, new Dictionary<string, string> { ["1"] = "100" }).Single();
        check(!XDocument.Parse(Encoding.UTF8.GetString(excludedPeriod.Xml)).Root!.Elements(cac + "InvoicePeriod").Any() &&
            !FrenchGroupedMappingResultBuilder15.CreateUnits(periodBytes, ublGroupGrossAmounts: new Dictionary<string, string> { ["1"] = "100" }).Complete,
            "Grouped UBL periods require explicit allocation and can be excluded");
        var linePeriodsSource = new XDocument(source);
        var linePeriodsDetail = linePeriodsSource.Descendants(cac + "InvoiceLine").Single(item => (string?)item.Element(cbc + "ID") == "2");
        linePeriodsDetail.Elements(cac + "InvoicePeriod").Remove();
        linePeriodsDetail.Elements().First(element => element.Name.Namespace == cac).AddBeforeSelf(
            new XElement(cac + "InvoicePeriod", new XElement(cbc + "Description", "First period")),
            new XElement(cac + "InvoicePeriod", new XElement(cbc + "Description", "Second period")));
        var linePeriodsBytes = Encoding.UTF8.GetBytes(linePeriodsSource.ToString(SaveOptions.DisableFormatting));
        var linePeriodsUnit = FrenchGroupedUnitInvoiceBuilder15.Create(linePeriodsBytes, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var linePeriodsOutput = XDocument.Parse(Encoding.UTF8.GetString(linePeriodsUnit.Xml)).Descendants(cac + "InvoiceLine").Single();
        check(linePeriodsOutput.Elements(cac + "InvoicePeriod").Count() == 2 &&
            linePeriodsDetail.Elements(cac + "InvoicePeriod").Zip(linePeriodsOutput.Elements(cac + "InvoicePeriod"), XNode.DeepEquals).All(equal => equal),
            "Grouped UBL detail retains repeated line periods in order");
        var result = XDocument.Parse(Encoding.UTF8.GetString(units.Single().Xml));
        check((string?)result.Root?.Element(cbc + "IssueTime") == "10:15:30" &&
            result.Root?.Element(cbc + "IssueDate")?.ElementsAfterSelf().FirstOrDefault()?.Name == cbc + "IssueTime",
            "Grouped UBL unit preserves issue time after issue date");
        var mapped = result.Descendants(cac + "InvoiceLine").Single();
        var names = mapped.Elements().Select(element => element.Name).ToArray();
        check((string?)mapped.Element(cbc + "TaxPointDate") == "2026-12-04" &&
            (string?)mapped.Element(cbc + "FreeOfChargeIndicator") == "false" &&
            Array.IndexOf(names, cbc + "TaxPointDate") < Array.IndexOf(names, cbc + "AccountingCost") &&
            Array.IndexOf(names, cbc + "AccountingCost") < Array.IndexOf(names, cbc + "FreeOfChargeIndicator") &&
            (string?)mapped.Element(cac + "Price")?.Element(cbc + "BaseQuantity") == "2" &&
            (string?)mapped.Element(cac + "Price")?.Element(cbc + "BaseQuantity")?.Attribute("unitCode") == "C62",
            "Grouped UBL unit invoices retain selected line facts and the source price basis in schema order");
        check((string?)mapped.Element(cbc + "AccountingCostCode") == "C1" &&
            (string?)mapped.Element(cbc + "AccountingCostCode")?.Attribute("listID") == "internal" &&
            (string?)mapped.Element(cbc + "PaymentPurposeCode") == "SUPP" &&
            (string?)mapped.Element(cac + "DespatchLineReference")?.Element(cac + "DocumentReference")?.Element(cbc + "ID") == "DESPATCH-1" &&
            (string?)mapped.Element(cac + "ReceiptLineReference")?.Element(cac + "DocumentReference")?.Element(cbc + "ID") == "RECEIPT-1" &&
            Array.IndexOf(names, cbc + "TaxPointDate") < Array.IndexOf(names, cbc + "AccountingCostCode") &&
            Array.IndexOf(names, cbc + "AccountingCostCode") < Array.IndexOf(names, cbc + "AccountingCost") &&
            Array.IndexOf(names, cbc + "AccountingCost") < Array.IndexOf(names, cbc + "PaymentPurposeCode") &&
            Array.IndexOf(names, cbc + "PaymentPurposeCode") < Array.IndexOf(names, cbc + "FreeOfChargeIndicator") &&
            Array.IndexOf(names, cac + "DespatchLineReference") < Array.IndexOf(names, cac + "ReceiptLineReference") &&
            Array.IndexOf(names, cac + "ReceiptLineReference") < Array.IndexOf(names, cac + "Item"),
            "Grouped UBL unit invoices retain selected accounting, payment-purpose and delivery-line references in schema order");
        var vatOnlyBuyer = new XDocument(source);
        // The unit conversion preserves these fields; the reporting projection must not
        // silently drop them, so use a separately selected source for report mapping.
        foreach (var reportingLine in vatOnlyBuyer.Root!.Elements(cac + "InvoiceLine"))
        {
            foreach (var field in new[] { cbc + "TaxPointDate", cbc + "AccountingCostCode", cbc + "AccountingCost", cbc + "PaymentPurposeCode", cbc + "FreeOfChargeIndicator", cac + "DespatchLineReference", cac + "ReceiptLineReference" })
                reportingLine.Elements(field).Remove();
        }
        vatOnlyBuyer.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!
            .Element(cac + "PartyLegalEntity")!.Element(cbc + "CompanyID")!.Remove();
        vatOnlyBuyer.Descendants(cac + "TaxSubtotal").Single().Element(cac + "TaxCategory")!.Element(cbc + "ID")!.Value = "Z";
        var vatBytes = Encoding.UTF8.GetBytes(vatOnlyBuyer.ToString(SaveOptions.DisableFormatting));
        var vatHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(vatBytes));
        var vatContext = new FrenchGroupedInvoiceReporting15Context(vatHash,
            new Dictionary<string, FrenchReporting15Envelope> { ["INV-1"] = envelope },
            new Dictionary<string, string> { ["1"] = "100" })
        {
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15>
            { ["INV-1"] = new(BuyerIdScheme: "0223") },
            HeaderNoteOccurrencesByInvoice = new Dictionary<string, IReadOnlyDictionary<int, bool>>
            { ["INV-1"] = new Dictionary<int, bool> { [0] = true } }
        };
        var vatReport = FrenchGroupedInvoiceReporting15.Create(vatBytes, vatContext);
        var vatReportXml = vatReport.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(vatReport.Documents[0].Document.Xml)) : null;
        var noScheme = FrenchGroupedInvoiceReporting15.Create(vatBytes, vatContext with { PartySchemesByInvoice = null });
        var missingVat = new XDocument(vatOnlyBuyer);
        missingVat.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Elements(cac + "PartyTaxScheme").Remove();
        var noVatBytes = Encoding.UTF8.GetBytes(missingVat.ToString(SaveOptions.DisableFormatting));
        var noVat = FrenchGroupedInvoiceReporting15.Create(noVatBytes, vatContext with { SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(noVatBytes)) });
        var foreignBuyer = new XDocument(missingVat);
        foreignBuyer.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PostalAddress")!
            .Element(cac + "Country")!.Element(cbc + "IdentificationCode")!.Value = "US";
        var foreignBytes = Encoding.UTF8.GetBytes(foreignBuyer.ToString(SaveOptions.DisableFormatting));
        var foreign = FrenchGroupedInvoiceReporting15.Create(foreignBytes, vatContext with
        {
            SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(foreignBytes)),
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0227") }
        });
        var foreignXml = foreign.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(foreign.Documents[0].Document.Xml)) : null;
        var foreignUnit = FrenchGroupedUnitInvoiceBuilder15.Create(foreignBytes, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var foreignUnitBuyer = XDocument.Parse(Encoding.UTF8.GetString(foreignUnit.Xml)).Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!;
        var vatUnit = FrenchGroupedUnitInvoiceBuilder15.Create(vatBytes, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var unitBuyer = XDocument.Parse(Encoding.UTF8.GetString(vatUnit.Xml)).Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!;
        var duplicateVat = new XDocument(vatOnlyBuyer);
        var vatScheme = duplicateVat.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PartyTaxScheme")!;
        vatScheme.AddAfterSelf(new XElement(vatScheme));
        var duplicateVatBytes = Encoding.UTF8.GetBytes(duplicateVat.ToString(SaveOptions.DisableFormatting));
        var duplicateVatResult = FrenchGroupedInvoiceReporting15.Create(duplicateVatBytes, vatContext with { SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateVatBytes)) });
        var duplicateLegal = new XDocument(vatOnlyBuyer);
        duplicateLegal.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PartyLegalEntity")!
            .Add(new XElement(cbc + "CompanyID", "123456789"), new XElement(cbc + "CompanyID", "987654321"));
        var duplicateLegalBytes = Encoding.UTF8.GetBytes(duplicateLegal.ToString(SaveOptions.DisableFormatting));
        var duplicateLegalResult = FrenchGroupedInvoiceReporting15.Create(duplicateLegalBytes, vatContext with { SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(duplicateLegalBytes)) });
        var mixedScheme = new XDocument(vatOnlyBuyer);
        mixedScheme.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PartyTaxScheme")!
            .Element(cac + "TaxScheme")!.Add(new XElement(cbc + "ID", "OTHER"));
        var mixedSchemeBytes = Encoding.UTF8.GetBytes(mixedScheme.ToString(SaveOptions.DisableFormatting));
        var mixedSchemeResult = FrenchGroupedInvoiceReporting15.Create(mixedSchemeBytes, vatContext with { SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(mixedSchemeBytes)) });
        var numericVat = new XDocument(vatOnlyBuyer);
        numericVat.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PartyTaxScheme")!.Element(cbc + "CompanyID")!.Value = "123456789";
        var numericBytes = Encoding.UTF8.GetBytes(numericVat.ToString(SaveOptions.DisableFormatting));
        var wrongLegalScheme = FrenchGroupedInvoiceReporting15.Create(numericBytes, vatContext with
        {
            SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(numericBytes)),
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0002") }
        });
        var numericView = FrenchBidirectional15UblReader.ReadMultiSeller(numericBytes, new Dictionary<string, string> { ["1"] = "100" }).Single();
        var roundTripBuyer = System.Text.Json.JsonSerializer.Deserialize<FrenchReportingParty15>(System.Text.Json.JsonSerializer.Serialize(numericView.Buyer))!;
        var roundTripLegal = FrenchGroupedInvoiceReporting15.CreateFromViews(numericBytes, [numericView with { Buyer = roundTripBuyer }], vatContext with
        {
            SourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(numericBytes)),
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0002") }
        });
        var directLegalRejected = false;
        try { FrenchReporting15DocumentBuilder.Create(envelope, [numericView with { Buyer = roundTripBuyer with { IdScheme = "0002" } }]); }
        catch (InvalidDataException) { directLegalRejected = true; }
        if (!vatReport.Complete) Console.Error.WriteLine("Grouped unit VAT fixture: " + System.Text.Json.JsonSerializer.Serialize(vatReport.Issues));
        check(vatReport.Complete && (string?)vatReportXml?.Descendants("Buyer").Single().Element("CompanyId") == "FR987" &&
            (string?)vatReportXml?.Descendants("Buyer").Single().Element("CompanyId")?.Attribute("schemeId") == "0223" &&
            unitBuyer.Element(cac + "PartyLegalEntity")?.Element(cbc + "CompanyID") is null &&
            (string?)unitBuyer.Element(cac + "PartyTaxScheme")?.Element(cbc + "CompanyID") == "FR987" &&
            !noScheme.Complete && noScheme.Documents.Count == 0 && !noVat.Complete && noVat.Documents.Count == 0 &&
            !duplicateVatResult.Complete && duplicateVatResult.Documents.Count == 0 && !duplicateLegalResult.Complete && duplicateLegalResult.Documents.Count == 0 &&
            !mixedSchemeResult.Complete && mixedSchemeResult.Documents.Count == 0 &&
            !wrongLegalScheme.Complete && wrongLegalScheme.Documents.Count == 0 &&
            roundTripBuyer.SourceLegalIdentifierMissing && !roundTripLegal.Complete && roundTripLegal.Documents.Count == 0 && directLegalRejected,
            "Multi-seller reporting derives a VAT-only buyer identifier only with an explicit reporting scheme");
        check(foreign.Complete && (string?)foreignXml?.Descendants("Buyer").Single().Element("CompanyId") == "USBuyer" &&
            (string?)foreignXml?.Descendants("Buyer").Single().Element("CompanyId")?.Attribute("schemeId") == "0227" &&
            foreignUnitBuyer.Element(cac + "PartyLegalEntity")?.Element(cbc + "CompanyID") is null && !foreignUnitBuyer.Elements(cac + "PartyTaxScheme").Any(),
            "Multi-seller reporting derives the explicit outside-EU buyer identifier from source country and legal name");
        var headerSource = new XDocument(vatOnlyBuyer);
        headerSource.Root!.Element(cac + "AccountingSupplierParty")!.AddBeforeSelf(new XElement(cac + "BillingReference",
            new XElement(cac + "InvoiceDocumentReference", new XElement(cbc + "ID", "OLD-UBL"), new XElement(cbc + "IssueDate", "2026-10-01"))));
        var headerBytes = Encoding.UTF8.GetBytes(headerSource.ToString(SaveOptions.DisableFormatting));
        var headerHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(headerBytes));
        var headerFacts = new FrenchGroupedHeaderReferenceContext15(headerHash, new Dictionary<string, bool> { ["INV-1"] = true });
        var headerReport = FrenchGroupedInvoiceReporting15.Create(headerBytes, vatContext with { SourceSha256 = headerHash, HeaderReferences = headerFacts });
        var headerReportXml = headerReport.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(headerReport.Documents[0].Document.Xml)) : null;
        var headerWithoutFacts = FrenchGroupedInvoiceReporting15.Create(headerBytes, vatContext with { SourceSha256 = headerHash });
        check(headerReport.Complete && (string?)headerReportXml?.Descendants("Invoice").Single().Elements("ReferencedDocument").Single().Element("ID") == "OLD-UBL" &&
            !headerWithoutFacts.Complete && headerWithoutFacts.Documents.Count == 0,
            "Raw grouped UBL reporting retains an explicitly allocated header invoice reference");
        var credit = new XDocument(source);
        XNamespace creditNs = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
        credit.Root!.Name = creditNs + "CreditNote";
        credit.Root.SetAttributeValue("xmlns", creditNs.NamespaceName);
        credit.Root.Element(cbc + "InvoiceTypeCode")!.Name = cbc + "CreditNoteTypeCode";
        credit.Root.Element(cbc + "CreditNoteTypeCode")!.Value = "381";
        foreach (var line in credit.Root.Elements(cac + "InvoiceLine").ToArray())
        {
            line.Name = cac + "CreditNoteLine";
            line.Element(cbc + "InvoicedQuantity")!.Name = cbc + "CreditedQuantity";
        }
        credit.Root.Elements(cac + "CreditNoteLine").Last().Element(cac + "DespatchLineReference")!.AddBeforeSelf(
            new XElement(cac + "DiscrepancyResponse", new XElement(cbc + "ReferenceID", "RESPONSE-1"), new XElement(cbc + "ResponseCode", "1")));
        var creditUnit = FrenchGroupedUnitInvoiceBuilder15.Create(Encoding.UTF8.GetBytes(credit.ToString(SaveOptions.DisableFormatting)),
            new Dictionary<string, string> { ["1"] = "100" }).Single();
        var creditLine = XDocument.Parse(Encoding.UTF8.GetString(creditUnit.Xml)).Descendants(cac + "CreditNoteLine").Single();
        var creditNames = creditLine.Elements().Select(element => element.Name).ToArray();
        check((string?)creditLine.Element(cac + "DiscrepancyResponse")?.Element(cbc + "ReferenceID") == "RESPONSE-1" &&
            Array.IndexOf(creditNames, cac + "DiscrepancyResponse") < Array.IndexOf(creditNames, cac + "DespatchLineReference"),
            "Grouped credit-note details retain their discrepancy response in UBL order");
        var bidirectional = new XDocument(source);
        var bRoot = bidirectional.Root!;
        bRoot.Element(cbc + "ProfileID")!.Value = "B9";
        bRoot.Element(cbc + "InvoiceTypeCode")!.Value = "389";
        bRoot.Element(cbc + "DocumentCurrencyCode")!.AddBeforeSelf(new XElement(cbc + "TaxPointDate", "2026-12-03"));
        var buyer = bRoot.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!;
        var existingLines = bRoot.Elements(cac + "InvoiceLine").ToArray();
        var inverseGroup = new XElement(existingLines[0]);
        var inverseDetail = new XElement(existingLines[1]);
        foreach (var (line, id) in new[] { (inverseGroup, "3"), (inverseDetail, "4") })
        {
            line.Element(cbc + "ID")!.Value = id;
            line.Element(cbc + "LineExtensionAmount")!.Value = "-100";
            line.Element(cac + "Item")!.Element(cac + "ManufacturerParty")!.ReplaceWith(new XElement(cac + "ManufacturerParty", buyer.Attributes(), buyer.Nodes()));
            line.Elements(cac + "DocumentReference").Elements(cbc + "ID").Single(field => (string?)field.Attribute("schemeID") == "AFL").Value = "INV-2";
            var parent = line.Element(cac + "BillingReference")!.Element(cac + "BillingReferenceLine");
            if (parent is not null) parent.Element(cbc + "ID")!.Value = "3";
            line.Element(cac + "Price")!.Element(cbc + "PriceAmount")!.Value = "-100";
        }
        var tax = new XElement(bRoot.Descendants(cac + "TaxSubtotal").Single());
        tax.Element(cbc + "TaxableAmount")!.Value = "-100";
        tax.Element(cac + "TaxCategory")!.Element(cbc + "TaxExemptionReason")!.Value = "#INV-2#";
        bRoot.Descendants(cac + "TaxSubtotal").Single().AddAfterSelf(tax);
        existingLines[1].AddAfterSelf(inverseGroup, inverseDetail);
        var bidirectionalBytes = Encoding.UTF8.GetBytes(bidirectional.ToString(SaveOptions.DisableFormatting));
        var grossEvidence = new Dictionary<string, string> { ["1"] = "100", ["3"] = "-100" };
        var inverseContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bidirectionalBytes)),
            new Dictionary<string, bool>())
        {
            InverseLineFieldsByInvoice = new Dictionary<string, IReadOnlyDictionary<string, bool>>
            { ["INV-2"] = new Dictionary<string, bool> { ["4"] = true } },
            InverseHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true }
        };
        var inversePriceSource = new XDocument(bidirectional);
        var inversePriceLine = inversePriceSource.Descendants(cac + "InvoiceLine").Single(item => (string?)item.Element(cbc + "ID") == "4");
        inversePriceLine.Element(cac + "Item")!.AddBeforeSelf(new XElement(cac + "PricingReference",
            new XElement(cac + "OriginalItemLocationQuantity", new XElement(cac + "Price", new XElement(cbc + "PriceAmount", new XAttribute("currencyID", "EUR"), "-120"),
                new XElement(cbc + "BaseQuantity", new XAttribute("unitCode", "C62"), "2"),
                new XElement(cac + "AllowanceCharge", new XElement(cbc + "ChargeIndicator", "false"), new XElement(cbc + "Amount", new XAttribute("currencyID", "EUR"), "-20"),
                    new XElement(cbc + "BaseAmount", new XAttribute("currencyID", "EUR"), "-120")))),
            new XElement(cac + "AlternativeConditionPrice", new XElement(cbc + "PriceAmount", new XAttribute("currencyID", "EUR"), "-100"))));
        inversePriceLine.Element(cac + "Price")!.AddAfterSelf(new XElement(cac + "ItemPriceExtension",
            new XElement(cbc + "Amount", new XAttribute("currencyID", "EUR"), "-100"),
            new XElement(cac + "TaxTotal", new XElement(cbc + "TaxAmount", new XAttribute("currencyID", "EUR"), "-19"))));
        var inversePriceBytes = Encoding.UTF8.GetBytes(inversePriceSource.ToString(SaveOptions.DisableFormatting));
        var inversePriceContext = inverseContext with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(inversePriceBytes)) };
        var inversePriceUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(inversePriceBytes, inversePriceContext, grossEvidence).Single(unit => unit.InvoiceId == "INV-2");
        var inversePriceOutput = XDocument.Parse(Encoding.UTF8.GetString(inversePriceUnit.Xml)).Descendants(cac + "InvoiceLine").Single();
        var pricing = inversePriceOutput.Element(cac + "PricingReference")!;
        check((string?)pricing.Descendants(cbc + "PriceAmount").First() == "120" &&
            (string?)pricing.Descendants(cbc + "BaseAmount").Single() == "120" &&
            (string?)pricing.Descendants(cbc + "Amount").Single() == "20" &&
            (string?)pricing.Descendants(cbc + "BaseQuantity").Single() == "2" &&
            (string?)inversePriceOutput.Element(cac + "ItemPriceExtension")?.Element(cbc + "Amount") == "100" &&
            (string?)inversePriceOutput.Element(cac + "ItemPriceExtension")?.Descendants(cbc + "TaxAmount").Single() == "19",
            "Inverse grouped UBL pricing reverses nested monetary amounts and preserves quantities");
        var unsupportedPrice = new XDocument(inversePriceSource);
        unsupportedPrice.Descendants(cac + "PricingReference").Single().Add(new XElement(cbc + "UnknownAmount", "-1"));
        var unsupportedPriceBytes = Encoding.UTF8.GetBytes(unsupportedPrice.ToString(SaveOptions.DisableFormatting));
        check(!FrenchGroupedMappingResultBuilder15.CreateUnits(unsupportedPriceBytes,
            inversePriceContext with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unsupportedPriceBytes)) }, grossEvidence).Complete,
            "Inverse grouped UBL pricing rejects unsupported monetary fields");
        var missingAllocationRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes,
            inverseContext with { InverseLineFieldsByInvoice = null }, grossEvidence); }
        catch (InvalidDataException) { missingAllocationRejected = true; }
        var missingHeaderRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes,
            inverseContext with { InverseHeaderFieldsByInvoice = null }, grossEvidence); }
        catch (InvalidDataException) { missingHeaderRejected = true; }
        var split = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes, inverseContext, grossEvidence);
        check(split.Count == 2 && split.All(unit => (string?)XDocument.Parse(Encoding.UTF8.GetString(unit.Xml)).Root?.Element(cbc + "TaxPointDate") == "2026-12-03"),
            "Both bidirectional UBL unit invoices retain the shared tax point date");
        var unboundBuyer = new XDocument(bidirectional);
        unboundBuyer.Root!.Element(cac + "AccountingCustomerParty")!.Element(cac + "Party")!.Element(cac + "PartyLegalEntity")!.Element(cbc + "CompanyID")!.Remove();
        var unboundRejected = false;
        try { FrenchBidirectional15UblReader.Read(Encoding.UTF8.GetBytes(unboundBuyer.ToString(SaveOptions.DisableFormatting)), new Dictionary<string, string> { ["1"] = "100", ["3"] = "-100" }); }
        catch (InvalidDataException) { unboundRejected = true; }
        check(unboundRejected, "A bidirectional buyer's legal identity remains required to bind the inverse group");
        var inverse = XDocument.Parse(Encoding.UTF8.GetString(split.Single(unit => unit.InvoiceId == "INV-2").Xml)).Descendants(cac + "InvoiceLine").Single();
        check(missingAllocationRejected && missingHeaderRejected && (string?)inverse.Element(cbc + "AccountingCostCode") == "C1" &&
            (string?)inverse.Element(cbc + "PaymentPurposeCode") == "SUPP" &&
            (string?)inverse.Element(cac + "DespatchLineReference")?.Element(cbc + "ID") == "D-1" &&
            (string?)inverse.Element(cac + "ReceiptLineReference")?.Element(cbc + "ID") == "R-1",
            "Source-bound inverse line allocation preserves the selected party-specific fields");
        var excludedContext = inverseContext with { InverseLineFieldsByInvoice = new Dictionary<string, IReadOnlyDictionary<string, bool>>
            { ["INV-2"] = new Dictionary<string, bool> { ["4"] = false } } };
        var excluded = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes, excludedContext, grossEvidence);
        var excludedLine = XDocument.Parse(Encoding.UTF8.GetString(excluded.Single(unit => unit.InvoiceId == "INV-2").Xml)).Descendants(cac + "InvoiceLine").Single();
        var badContextRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes,
            inverseContext with { InputSha256 = new string('0', 64) }, grossEvidence); }
        catch (InvalidDataException) { badContextRejected = true; }
        var unknownLineRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bidirectionalBytes,
            inverseContext with { InverseLineFieldsByInvoice = new Dictionary<string, IReadOnlyDictionary<string, bool>>
                { ["INV-2"] = new Dictionary<string, bool> { ["missing"] = true } } }, grossEvidence); }
        catch (InvalidDataException) { unknownLineRejected = true; }
        check(excludedLine.Element(cbc + "AccountingCostCode") is null && excludedLine.Element(cac + "DespatchLineReference") is null &&
            badContextRejected && unknownLineRejected, "Inverse allocations distinguish explicit exclusion, stale evidence and unknown lines");
        var inverseHeaderSource = new XDocument(bidirectional);
        inverseHeaderSource.Root!.Element(cac + "AccountingSupplierParty")!.AddBeforeSelf(
            new XElement(cac + "OrderReference", new XElement(cbc + "ID", "ORDER-INV")));
        inverseHeaderSource.Root.Element(cac + "TaxTotal")!.AddBeforeSelf(
            new XElement(cac + "PaymentMeans", new XElement(cbc + "PaymentMeansCode", "30"), new XElement(cbc + "PaymentID", "PAY-INV")));
        var inverseHeaderBytes = Encoding.UTF8.GetBytes(inverseHeaderSource.ToString(SaveOptions.DisableFormatting));
        var headerAllocation = inverseContext with
        {
            InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(inverseHeaderBytes)),
            InverseHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true },
            InversePaymentFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true }
        };
        var missingPaymentRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(inverseHeaderBytes,
            headerAllocation with { InversePaymentFieldsByInvoice = null }, grossEvidence); }
        catch (InvalidDataException) { missingPaymentRejected = true; }
        var allocated = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(inverseHeaderBytes, headerAllocation, grossEvidence);
        var allocatedRoot = XDocument.Parse(Encoding.UTF8.GetString(allocated.Single(unit => unit.InvoiceId == "INV-2").Xml)).Root!;
        var omitted = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(inverseHeaderBytes, headerAllocation with
        {
            InverseHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = false },
            InversePaymentFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = false }
        }, grossEvidence);
        var omittedRoot = XDocument.Parse(Encoding.UTF8.GetString(omitted.Single(unit => unit.InvoiceId == "INV-2").Xml)).Root!;
        check(missingPaymentRejected && (string?)allocatedRoot.Element(cac + "OrderReference")?.Element(cbc + "ID") == "ORDER-INV" &&
            (string?)allocatedRoot.Element(cac + "PaymentMeans")?.Element(cbc + "PaymentID") == "PAY-INV" &&
            omittedRoot.Element(cac + "OrderReference") is null && omittedRoot.Element(cac + "PaymentMeans") is null && !omittedRoot.Elements(cbc + "Note").Any(),
            "Inverse header and payment allocations independently retain or exclude the captured fields");
        var detailedSource = new XDocument(inverseHeaderSource);
        detailedSource.Root!.Element(cbc + "Note")!.AddAfterSelf(new XElement(cbc + "Note", "#AAB#Second note"));
        detailedSource.Root.Element(cbc + "InvoiceTypeCode")!.AddBeforeSelf(new XElement(cbc + "DueDate", "2026-12-31"));
        detailedSource.Root.Element(cac + "PaymentMeans")!.AddBeforeSelf(new XElement(cac + "Delivery", new XElement(cbc + "ActualDeliveryDate", "2026-12-09")));
        detailedSource.Root.Element(cac + "PaymentMeans")!.AddAfterSelf(new XElement(cac + "PaymentMeans",
            new XElement(cbc + "PaymentMeansCode", "30"), new XElement(cbc + "PaymentID", "PAY-SECOND")));
        var detailedBytes = Encoding.UTF8.GetBytes(detailedSource.ToString(SaveOptions.DisableFormatting));
        var decisions = new FrenchGroupedInverseFieldFact15[]
        {
            new("header", null, "Note", 0, true), new("header", null, "Note", 1, false),
            new("header", null, "OrderReference", 0, false), new("header", null, "Delivery", 0, false),
            new("payment", null, "DueDate", 0, false),
            new("payment", null, "PaymentMeans", 0, true), new("payment", null, "PaymentMeans", 1, false),
            new("line", "4", "AccountingCostCode", 0, false), new("line", "4", "AccountingCost", 0, true),
            new("line", "4", "PaymentPurposeCode", 0, false), new("line", "4", "DespatchLineReference", 0, true),
            new("line", "4", "ReceiptLineReference", 0, false)
        };
        var detailedContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(detailedBytes)), new Dictionary<string, bool>())
        { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>> { ["INV-2"] = decisions } };
        var detailed = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes, detailedContext, grossEvidence);
        var detailedRoot = XDocument.Parse(Encoding.UTF8.GetString(detailed.Single(unit => unit.InvoiceId == "INV-2").Xml)).Root!;
        var detailedLine = detailedRoot.Element(cac + "InvoiceLine")!;
        var incompleteRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes, detailedContext with
            { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>> { ["INV-2"] = decisions.Skip(1).ToArray() } }, grossEvidence); }
        catch (InvalidDataException) { incompleteRejected = true; }
        var duplicateRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes, detailedContext with
            { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>> { ["INV-2"] = decisions.Append(decisions[0]).ToArray() } }, grossEvidence); }
        catch (InvalidDataException) { duplicateRejected = true; }
        var conflictRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes,
            detailedContext with { InversePaymentFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true } }, grossEvidence); }
        catch (InvalidDataException) { conflictRejected = true; }
        var staleFineRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes,
            detailedContext with { InputSha256 = new string('0', 64) }, grossEvidence); }
        catch (InvalidDataException) { staleFineRejected = true; }
        var wrongOccurrenceRejected = false;
        var wrongOccurrence = decisions.Select((fact, index) => index == 1 ? fact with { Occurrence = 2 } : fact).ToArray();
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(detailedBytes, detailedContext with
            { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>> { ["INV-2"] = wrongOccurrence } }, grossEvidence); }
        catch (InvalidDataException) { wrongOccurrenceRejected = true; }
        var unsupportedSource = new XDocument(detailedSource);
        unsupportedSource.Root!.Elements(cac + "InvoiceLine").Single(line => (string?)line.Element(cbc + "ID") == "4")
            .Add(new XElement(cac + "SubInvoiceLine", new XElement(cbc + "ID", "NESTED")));
        var unsupportedBytes = Encoding.UTF8.GetBytes(unsupportedSource.ToString(SaveOptions.DisableFormatting));
        var unsupportedRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(unsupportedBytes,
            detailedContext with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unsupportedBytes)) }, grossEvidence); }
        catch (InvalidDataException) { unsupportedRejected = true; }
        check(detailedRoot.Elements(cbc + "Note").Count() == 1 && detailedRoot.Element(cac + "OrderReference") is null &&
            detailedRoot.Element(cac + "Delivery") is null && detailedRoot.Element(cbc + "DueDate") is null &&
            (string?)detailedRoot.Elements(cac + "PaymentMeans").Single().Element(cbc + "PaymentID") == "PAY-INV" &&
            detailedLine.Element(cbc + "AccountingCostCode") is null && (string?)detailedLine.Element(cbc + "AccountingCost") == "Cost" &&
            detailedLine.Element(cbc + "PaymentPurposeCode") is null && detailedLine.Element(cac + "DespatchLineReference") is not null &&
            detailedLine.Element(cac + "ReceiptLineReference") is null && incompleteRejected && duplicateRejected && conflictRejected &&
            staleFineRejected && wrongOccurrenceRejected && unsupportedRejected,
            "Fine-grained UBL inverse allocation binds each source occurrence and rejects incomplete or conflicting decisions");
        var referenceSource = new XDocument(inverseHeaderSource);
        var supplier = referenceSource.Root!.Element(cac + "AccountingSupplierParty")!;
        foreach (var referenceId in new[] { "HEADER-1", "HEADER-2" })
            supplier.AddBeforeSelf(new XElement(cac + "BillingReference", new XElement(cac + "InvoiceDocumentReference",
                new XElement(cbc + "ID", referenceId), new XElement(cbc + "IssueDate", "2026-10-01"))));
        var inverseSourceGroup = referenceSource.Root.Elements(cac + "InvoiceLine").Single(line => (string?)line.Element(cbc + "ID") == "3");
        inverseSourceGroup.Element(cac + "DocumentReference")!.AddBeforeSelf(new XElement(cac + "BillingReference",
            new XElement(cac + "InvoiceDocumentReference", new XElement(cbc + "ID", "GROUP-PRIOR"))));
        var referenceBytes = Encoding.UTF8.GetBytes(referenceSource.ToString(SaveOptions.DisableFormatting));
        var referenceContext = headerAllocation with
        {
            InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(referenceBytes)),
            ByInvoice = new Dictionary<string, bool> { ["INV-1"] = false },
            HeaderReferenceOccurrencesByInvoice = new Dictionary<string, IReadOnlyDictionary<int, bool>>
            { ["INV-2"] = new Dictionary<int, bool> { [0] = true, [1] = false } }
        };
        var allocatedReferences = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(referenceBytes, referenceContext, grossEvidence);
        var referenceRoot = XDocument.Parse(Encoding.UTF8.GetString(allocatedReferences.Single(unit => unit.InvoiceId == "INV-2").Xml)).Root!;
        var referenceIds = referenceRoot.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference").Elements(cbc + "ID").Select(id => id.Value).ToArray();
        check(referenceIds.SequenceEqual(new[] { "GROUP-PRIOR", "HEADER-1" }),
            "Inverse unit preserves its own prior reference alongside individually allocated source header references");
        var pointDate = detail.Element(cbc + "TaxPointDate")!;
        pointDate.AddAfterSelf(new XElement(pointDate));
        var rejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), new Dictionary<string, string> { ["1"] = "100" }); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "A duplicate selected UBL line tax date is not silently discarded");
    }
}
