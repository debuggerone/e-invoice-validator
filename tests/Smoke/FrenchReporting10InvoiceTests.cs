using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

internal static class FrenchReporting10InvoiceTests
{
    internal static void Run()
    {
        static void Assert(bool condition) { if (!condition) throw new Exception("Flow 10.1 invoice assertion failed."); }
        static bool Has(FrenchReporting15Result result, string rule) => result.Issues.Any(x => x.Rule == rule);
        var sourceIdentityXml = Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-11-01</cbc:IssueDate><cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty></Invoice>");
        var lookup = new FrenchInvoice15DuplicateEvidence(Convert.ToHexString(SHA256.HashData(sourceIdentityXml)), new FrenchInvoiceIdentity("INV-1", 2026, "123456789"), true);
        var lookupContext = new FrenchInvoiceContext15Evidence(null, null, true) { DuplicateEvidence = lookup };
        Assert(FrenchInvoiceContext15.BindDuplicate(sourceIdentityXml, lookupContext) == true);
        Assert(FrenchInvoiceContext15.BindDuplicate(sourceIdentityXml, lookupContext with { DuplicateEvidence = lookup with { InputSha256 = new string('0', 64) } }) is null);
        Assert(FrenchInvoiceContext15.BindDuplicate(sourceIdentityXml, lookupContext with { DuplicateEvidence = lookup with { Identity = lookup.Identity with { InvoiceNumber = "OTHER" } } }) is null);
        Assert(FrenchInvoiceContext15.BindDuplicate(sourceIdentityXml, lookupContext with { IsDuplicate = false }) is null);
        var seller = new FrenchReportingParty15("FRSeller", "Seller") { IdScheme = "0227", Country = "FR" };
        var buyer = new FrenchReportingParty15("DEBuyer", "Buyer") { IdScheme = "0227", Country = "DE" };
        var view = new FrenchReportingView15("INV-1", "380", "B1", seller, buyer, null, 0m, null, 100m, 100m, null, null,
            [], [new FrenchReportingTax15("Export", 100m, 0m) { CategoryCode = "E", Rate = 0m, ExemptionCode = "VATEX-EU-132" }])
        {
            IssueDate = new DateOnly(2026, 11, 1), InvoiceCurrency = "EUR",
            SellerTaxRepresentative = new FrenchReportingTaxRepresentative15("FR123", "VA"),
            DocumentAdjustments = [new(false, 10m, "S", 20m), new(true, 2m, "O", null)]
        };
        var invoice = FrenchReporting15InvoiceFragment.Create(view);
        var longExemption = view with { TaxBreakdowns = [new FrenchReportingTax15(new string('A', 1023) + "😀X", 100m, 0m) { CategoryCode = "E", Rate = 0m, ExemptionCode = "VATEX-EU-132" }] };
        var mappedExemption = FrenchReporting15InvoiceFragment.Create(longExemption).Descendants("TaxExemptionReason").Single().Value;
        Assert(mappedExemption == new string('A', 1023) + "😀");
        var envelope = new FrenchReporting15Envelope("REPORT-1", "IN", new DateTime(2026, 12, 9),
            "123456789", "0002", "Sender", "SE", "123456789", "Issuer", "SE",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 10));
        var refusedLoss = false;
        try { FrenchReporting15DocumentBuilder.Create(envelope, [longExemption]); }
        catch (InvalidDataException ex) when (ex.Message.Contains("BR-FR-MAP-18", StringComparison.Ordinal)) { refusedLoss = true; }
        Assert(refusedLoss);
        var document = FrenchReporting15DocumentBuilder.Create(envelope, [view]);
        Assert(!document.FullCoverageEstablished && Encoding.UTF8.GetString(document.Xml).Contains("<SellerTaxRepresentative>"));
        var flow1Source = Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cbc:Note>#TXD#MEMBRE_ASSUJETTI_UNIQUE</cbc:Note><cac:InvoicePeriod><cbc:DescriptionCode>35</cbc:DescriptionCode></cac:InvoicePeriod></Invoice>");
        var mappedFlow1 = FrenchInvoice15Flow1Builder.Create(flow1Source);
        var flow1Text = Encoding.UTF8.GetString(mappedFlow1.Xml);
        Assert(!mappedFlow1.FullCoverageEstablished && mappedFlow1.SourceSha256 == Convert.ToHexString(SHA256.HashData(flow1Source)).ToLowerInvariant() &&
            flow1Text.Contains("#TXD#Membre d'un assujetti unique") && flow1Text.Contains(">3</cbc:DescriptionCode>"));
        var outOfScopeSource = Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cac:AllowanceCharge><cac:TaxCategory><cbc:ID>O</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge><cac:InvoiceLine><cac:Item><cac:ClassifiedTaxCategory><cbc:ID>O</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine></Invoice>");
        var mappedRates = Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.Create(outOfScopeSource).Xml);
        Assert(mappedRates.Split(">0</cbc:Percent>", StringSplitOptions.None).Length == 3);
        var priceSource = Encoding.UTF8.GetBytes("<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cac:InvoiceLine><cac:Price><cbc:PriceAmount currencyID=\"EUR\">10</cbc:PriceAmount></cac:Price></cac:InvoiceLine></Invoice>");
        var mappedPrice = Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.Create(priceSource).Xml);
        Assert(mappedPrice.Contains("<cbc:ChargeIndicator>false</cbc:ChargeIndicator>") && mappedPrice.Contains("<cbc:BaseAmount currencyID=\"EUR\">10</cbc:BaseAmount>"));
        var vatContext = new FrenchInvoice15Flow1VatContext(Convert.ToHexString(SHA256.HashData(flow1Source)), true, true);
        var mappedDebits = Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.CreateWithVatContext(flow1Source, vatContext).Xml);
        Assert(mappedDebits.Contains(">3</cbc:DescriptionCode>"));
        Assert(FrenchVatDebitOption15Supplement.Check(flow1Source, true, true).Issues.Count == 0);
        var ciiDeliveryDebit = Encoding.UTF8.GetBytes("""<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:CategoryCode>S</a:CategoryCode><a:DueDateTypeCode>29</a:DueDateTypeCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""");
        Assert(FrenchVatDebitOption15Supplement.Check(ciiDeliveryDebit, true, true).Issues.Count == 0);
        var ciiMixedEligible = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ciiDeliveryDebit).Replace("</a:ApplicableHeaderTradeSettlement>", "<a:ApplicableTradeTax><a:TypeCode>VAT</a:TypeCode><a:DueDateTypeCode>5</a:DueDateTypeCode></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>"));
        var bothEligible = FrenchVatDebitOption15Supplement.Check(ciiMixedEligible, true, true);
        var unknownTaxType = FrenchVatDebitOption15Supplement.Check(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ciiDeliveryDebit).Replace("<a:TypeCode>VAT</a:TypeCode>", "")), true, true);
        Assert(bothEligible.Complete && bothEligible.Issues.Count == 0 && !unknownTaxType.Complete && !unknownTaxType.Issues.Any(i => i.Severity == "error"));

        var ciiDebitContext = new FrenchInvoice15Flow1VatContext(Convert.ToHexString(SHA256.HashData(ciiDeliveryDebit)), true, true);
        Assert(Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.CreateWithVatContext(ciiDeliveryDebit, ciiDebitContext).Xml).Contains(">5</a:DueDateTypeCode>"));

        var unboundVatRejected = false;
        try { FrenchInvoice15Flow1Builder.CreateWithVatContext(flow1Source, vatContext with { InputSha256 = new string('0', 64) }); }
        catch (InvalidDataException) { unboundVatRejected = true; }
        Assert(unboundVatRejected);
        var groupedFlow1Rejected = false;
        try { FrenchInvoice15Flow1Builder.Create(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(flow1Source).Replace("<cbc:Note>", "<cbc:ProfileID>S8</cbc:ProfileID><cbc:Note>"))); }
        catch (InvalidDataException) { groupedFlow1Rejected = true; }
        Assert(groupedFlow1Rejected);
        var correctionSource = Encoding.UTF8.GetBytes("<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode></CreditNote>");
        var correctionHash = Convert.ToHexString(SHA256.HashData(correctionSource)).ToLowerInvariant();
        var correctionView = view with { InvoiceType = "381", PreviousInvoiceId = "OLD-1", PreviousInvoiceDate = new DateOnly(2026, 10, 1), SourceSha256 = correctionHash };
        var correctionEnvelopes = new Dictionary<string, FrenchReporting15Envelope> { [correctionView.InvoiceId] = envelope };
        var correctionFlow = FrenchCorrectionFlow10Builder.CreateFromViews(correctionSource, [correctionView], correctionEnvelopes);
        Assert(correctionFlow.Count == 1 && !correctionFlow[0].FullCoverageEstablished && correctionFlow[0].SourceSha256 == correctionHash &&
            Encoding.UTF8.GetString(correctionFlow[0].Document.Xml).Contains("<ID>OLD-1</ID>") &&
            FrenchTransactionReporting15Validator.CheckReferences(correctionFlow[0].Document.Xml) is { Complete: true, Issues.Count: 0 });
        var secondCorrection = correctionView with { InvoiceId = "INV-2", PreviousInvoiceId = "OLD-2" };
        var twoEnvelopes = new Dictionary<string, FrenchReporting15Envelope>
        {
            [correctionView.InvoiceId] = envelope,
            [secondCorrection.InvoiceId] = envelope with { TransmissionId = "REPORT-2" }
        };
        var twoFlows = FrenchCorrectionFlow10Builder.CreateFromViews(correctionSource, [correctionView, secondCorrection], twoEnvelopes);
        Assert(twoFlows.Count == 2 && Encoding.UTF8.GetString(twoFlows[0].Document.Xml).Contains("<ID>OLD-1</ID>") &&
            Encoding.UTF8.GetString(twoFlows[1].Document.Xml).Contains("<ID>OLD-2</ID>") &&
            !Encoding.UTF8.GetString(twoFlows[1].Document.Xml).Contains("<ID>OLD-1</ID>"));
        var unmatchedSourceRejected = false;
        try { FrenchCorrectionFlow10Builder.CreateFromViews(correctionSource, [correctionView with { SourceSha256 = new string('0', 64) }], correctionEnvelopes); }
        catch (InvalidDataException) { unmatchedSourceRejected = true; }
        Assert(unmatchedSourceRejected);
        var wrongSourceTypeRejected = false;
        try { FrenchCorrectionFlow10Builder.CreateFromViews(correctionSource, [correctionView with { InvoiceType = "396" }], correctionEnvelopes); }
        catch (InvalidDataException) { wrongSourceTypeRejected = true; }
        Assert(wrongSourceTypeRejected);
        var missingReferenceRejected = false;
        try { FrenchCorrectionFlow10Builder.CreateFromViews(correctionSource, [correctionView with { PreviousInvoiceId = null, PreviousInvoiceDate = null }], correctionEnvelopes); }
        catch (InvalidDataException) { missingReferenceRejected = true; }
        Assert(missingReferenceRejected);
        var ublTemplate = Encoding.UTF8.GetBytes("<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\"><cbc:ID>INV-1</cbc:ID><cbc:ProfileID>B1</cbc:ProfileID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cac:AccountingSupplierParty/></CreditNote>");
        var ciiTemplate = Encoding.UTF8.GetBytes("<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>B1</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:ID>INV-1</a:ID><a:TypeCode>381</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:ReceivableSpecifiedTradeAccountingAccount/></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>");
        foreach (var template in new[] { ublTemplate, ciiTemplate })
        {
            var flow1 = FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, correctionView, template);
            var projected = Encoding.UTF8.GetString(flow1.Xml);
            Assert(!flow1.FullCoverageEstablished && flow1.SourceSha256 == correctionHash && projected.Contains("OLD-1") &&
                (projected.Contains("2026-10-01") || projected.Contains("20261001")));
            var wrongTargetRejected = false;
            try { FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, correctionView with { InvoiceId = "OTHER" }, template); }
            catch (InvalidDataException) { wrongTargetRejected = true; }
            Assert(wrongTargetRejected);
        }
        var wrongFlow1TypeRejected = false;
        try { FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, correctionView with { InvoiceType = "396" }, ublTemplate); }
        catch (InvalidDataException) { wrongFlow1TypeRejected = true; }
        Assert(wrongFlow1TypeRejected);
        var signedTemplate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ublTemplate).Replace("<cac:AccountingSupplierParty/>", "<cac:Signature/><cac:AccountingSupplierParty/>"));
        var signedRejected = false;
        try { FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, correctionView, signedTemplate); }
        catch (InvalidDataException) { signedRejected = true; }
        Assert(signedRejected);
        var rebateSource = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(correctionSource).Replace(">381<", ">262<")
            .Replace("xmlns:cbc=", "xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=")
            .Replace("</CreditNote>", "<cac:InvoicePeriod><cbc:StartDate>2026-01-01</cbc:StartDate></cac:InvoicePeriod><cac:ContractDocumentReference><cbc:ID>CONTRACT-1</cbc:ID></cac:ContractDocumentReference></CreditNote>"));
        var rebateCandidate = Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.Create(rebateSource).Xml);
        Assert(rebateCandidate.Contains(">381<") && rebateCandidate.Contains("CONTRACT-1") && rebateCandidate.Contains("2026-01-01"));
        var rebateView = correctionView with { InvoiceType = "262", SourceSha256 = Convert.ToHexString(SHA256.HashData(rebateSource)),
            PreviousInvoiceId = null, PreviousInvoiceDate = null, ContractReference = "CONTRACT-1", BillingPeriodStart = new DateOnly(2026, 1, 1) };
        var rebateTemplate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ublTemplate).Replace(">381<", ">262<"));
        var rebateFlow1 = FrenchCorrectionFlow1ReferenceWriter.Apply(rebateSource, rebateView, rebateTemplate);
        Assert(Encoding.UTF8.GetString(rebateFlow1.Xml).Contains(">381<") && Encoding.UTF8.GetString(rebateFlow1.Xml).Contains("CONTRACT-1") &&
            Encoding.UTF8.GetString(rebateFlow1.Xml).Contains("2026-01-01"));
        var derivedRebateView = rebateView with { ContractReference = null, BillingPeriodStart = null };
        var rebateFlow10 = FrenchCorrectionFlow10Builder.CreateFromViews(rebateSource, [derivedRebateView], correctionEnvelopes);
        Assert(Encoding.UTF8.GetString(rebateFlow10[0].Document.Xml).Contains("<TypeCode>381</TypeCode>") &&
            Encoding.UTF8.GetString(rebateFlow10[0].Document.Xml).Contains("CONTRACT-1") &&
            Encoding.UTF8.GetString(rebateFlow10[0].Document.Xml).Contains("20260101"));
        var contradictoryRebateRejected = false;
        try { FrenchCorrectionFlow10Builder.CreateFromViews(rebateSource, [rebateView with { ContractReference = "OTHER" }], correctionEnvelopes); }
        catch (InvalidDataException) { contradictoryRebateRejected = true; }
        Assert(contradictoryRebateRejected);
        var lineView = correctionView with { PreviousInvoiceId = null, PreviousInvoiceDate = null,
            Details = [new FrenchReportingDetail15("C1", "FRSeller", "INV-1", 1m, 1m, [], []) { PreviousInvoiceId = "OLD-1", PreviousInvoiceDate = new DateOnly(2026, 10, 1) }] };
        var ublLineTemplate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ublTemplate).Replace("</CreditNote>",
            "<cac:CreditNoteLine><cbc:ID>C1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD-1</cbc:ID><cbc:IssueDate>2026-10-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference></cac:CreditNoteLine></CreditNote>"));
        var ciiLineTemplate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ciiTemplate).Replace("<a:ApplicableHeaderTradeSettlement>",
            "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>C1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeSettlement><a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD-1</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">20261001</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem><a:ApplicableHeaderTradeSettlement>"));
        foreach (var template in new[] { ublLineTemplate, ciiLineTemplate })
        {
            var lineFlow = FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, lineView, template);
            Assert(Encoding.UTF8.GetString(lineFlow.Xml).Contains("OLD-1"));
            var unrelatedLineRejected = false;
            try { FrenchCorrectionFlow1ReferenceWriter.Apply(correctionSource, lineView with { Details = [lineView.Details[0] with { PreviousInvoiceId = "OTHER" }] }, template); }
            catch (InvalidDataException) { unrelatedLineRejected = true; }
            Assert(unrelatedLineRejected);
        }
        Assert(!invoice.Elements("Line").Any());
        Assert((string?)invoice.Element("SellerTaxRepresentative")?.Element("TaxRegistrationId")?.Attribute("schemeId") == "VA");
        var adjustments = invoice.Elements("AllowanceCharge").ToArray();
        Assert(adjustments.Length == 2 && (string?)adjustments[0].Attribute("ChargeIndicator") == "false" &&
            (string?)adjustments[0].Element("TaxCategoryCode") == "S" && (string?)adjustments[0].Element("TaxPercent") == "20" &&
            (string?)adjustments[1].Attribute("ChargeIndicator") == "true" && (string?)adjustments[1].Element("TaxPercent") == "0");
        var rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { DocumentAdjustments = [new(false, 10m, "S", null)] }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { HasUnallocatedSourceHeaderData = true }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { SellerTaxRepresentative = null }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { Buyer = buyer with { Country = null } }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);

        byte[] Report(string body) => Encoding.UTF8.GetBytes("<Report><TransactionsReport><Invoice>" + body + "</Invoice></TransactionsReport></Report>");
        var structure = FrenchTransactionReporting15Validator.CheckInvoiceStructure(Report(invoice.ToString()));
        Assert(!structure.Complete || structure.Issues.Count > 0); // A nested invoice is not a valid invoice body.
        var serialized = Encoding.UTF8.GetBytes("<Report><TransactionsReport>" + invoice + "</TransactionsReport></Report>");
        Assert(FrenchTransactionReporting15Validator.CheckInvoiceStructure(serialized) is { Complete: true, Issues.Count: 0 });
        var missingUnit = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("<TaxAmount CurrencyCode=\"EUR\">", "<TaxAmount>"));
        Assert(Has(FrenchTransactionReporting15Validator.CheckInvoiceStructure(missingUnit), "FR-REPORTING-10-1-CARDINALITY"));
        var missingCountry = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("<CountryId>DE</CountryId>", ""));
        Assert(Has(FrenchTransactionReporting15Validator.CheckInvoiceStructure(missingCountry), "FR-REPORTING-10-1-CARDINALITY"));
        var duplicatedBuyer = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("</Buyer>", "</Buyer><Buyer/>"));
        Assert(!FrenchTransactionReporting15Validator.CheckInvoiceStructure(duplicatedBuyer).Complete);
        var categoryE = "<TaxSubTotal><TaxCategory><Code>E</Code></TaxCategory></TaxSubTotal>";
        var badTax = Report(categoryE + "<AllowanceCharge ChargeIndicator=\"false\"><TaxCategoryCode>S</TaxCategoryCode></AllowanceCharge>" +
            "<AllowanceCharge ChargeIndicator=\"true\"><TaxCategoryCode>L</TaxCategoryCode></AllowanceCharge>");
        var taxResult = FrenchTransactionReporting15Validator.CheckTaxDetails(badTax);
        Assert(Has(taxResult, "FR-PPF-G1-102") && Has(taxResult, "FR-PPF-G6-18") && Has(taxResult, "FR-PPF-G2-31"));
        var goodTax = Report(categoryE + "<SellerTaxRepresentative><TaxRegistrationId schemeId=\"VA\">FR123</TaxRegistrationId></SellerTaxRepresentative>" +
            "<AllowanceCharge ChargeIndicator=\"0\"><TaxCategoryCode>O</TaxCategoryCode></AllowanceCharge>");
        Assert(FrenchTransactionReporting15Validator.CheckTaxDetails(goodTax) is { Complete: true, Issues.Count: 0 });
        var ambiguousTax = Report(categoryE + "<Seller><TaxRegistrationId>A</TaxRegistrationId><TaxRegistrationId>B</TaxRegistrationId></Seller>");
        Assert(!FrenchTransactionReporting15Validator.CheckTaxDetails(ambiguousTax).Complete);

        var registrationReport = Report("<Seller><CompanyId schemeId=\"0002\">123456789</CompanyId></Seller>" +
            "<Buyer><CompanyId schemeId=\"0227\">DEBuyer</CompanyId></Buyer>");
        var hash = Convert.ToHexString(SHA256.HashData(registrationReport));
        var evidence = new FrenchReportingRegistrationEvidence(hash, new Dictionary<int, FrenchReportingRegistrationContext>
        {
            [0] = new(new(true, true), new(false, null))
        });
        Assert(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, evidence) is { Complete: true, Issues.Count: 0 });
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, null).Complete);
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, evidence with { InputSha256 = new string('0', 64) }).Complete);
        var buyerRegistered = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, true), new(true, null)) } };
        Assert(Has(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, buyerRegistered), "FR-PPF-G1-66"));
        var extraneousAggregateContext = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, true), new(true, null), true) } };
        var extraneousResult = FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, extraneousAggregateContext);
        Assert(!extraneousResult.Complete && Has(extraneousResult, "FR-PPF-G1-66"));
        var altered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(registrationReport).Replace("123456789", "987654321"));
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(altered, evidence).Complete);
        var unknownRegistry = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, null), new(false, null)) } };
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, unknownRegistry).Complete);
        var unlisted = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, false), new(false, null)) } };
        Assert(Has(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, unlisted), "FR-PPF-G1-65"));
        var aggregate = Encoding.UTF8.GetBytes("<Report><TransactionsReport><Transactions /></TransactionsReport></Report>");
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(aggregate, null).Complete);
        var aggregateEvidence = new FrenchReportingRegistrationEvidence(Convert.ToHexString(SHA256.HashData(aggregate)),
            new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, true), null, true, "123456789") });
        var unboundAggregate = FrenchTransactionReporting15Validator.CheckRegistration(aggregate, aggregateEvidence);
        Assert(!unboundAggregate.Complete && !unboundAggregate.Issues.Any(i => i.Rule == "FR-PPF-G1-69" && i.Severity == "error"));
        var unregisteredAggregate = aggregateEvidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, false), null, true, "123456789") } };
        Assert(FrenchTransactionReporting15Validator.CheckRegistration(aggregate, unregisteredAggregate).Issues.Any(i => i.Rule == "FR-PPF-G1-69" && i.Severity == "error"));
        var missingAggregateSiren = aggregateEvidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, true), null, true) } };
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(aggregate, missingAggregateSiren).Complete);
        var composite = FrenchTransactionReporting15Composite.Check(registrationReport, new DateOnly(2026, 12, 1), false, null,
            null, null, null, null, null, null, null, buyerRegistered);
        Assert(composite.Outcome == "rejected" && composite.Issues.Any(x => x.Rule == "FR-PPF-G1-66"));
    }
}
