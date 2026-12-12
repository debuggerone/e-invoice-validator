// Exercises French invoice identity, payment, and process requirements.

using System.Text;

internal static class FrenchInvoiceIdentitySmokeCases
{
    internal static void Run(Action<bool, string> check, EInvoice.Validation.LoadedRulePackage emptyInvoicePackage)
    {
        const string identityXml = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-12-10</cbc:IssueDate><cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty></Invoice>""";
        var missingPartyFields = EInvoice.SDK.France.FrenchInvoice15PartyRequirements.Check(Encoding.UTF8.GetBytes(identityXml));
        var paidXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ProfileID>B2</cbc:ProfileID><cbc:DueDate>2026-12-09</cbc:DueDate><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>120.00</cbc:TaxInclusiveAmount><cbc:PrepaidAmount>120.00</cbc:PrepaidAmount><cbc:PayableAmount>0.00</cbc:PayableAmount></cac:LegalMonetaryTotal><cbc:ID>INV-1</cbc:ID>");
        var paidCorrect = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml), new DateOnly(2026, 12, 9));
        var paidWrong = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml.Replace("<cbc:PayableAmount>0.00", "<cbc:PayableAmount>5.00")));
        var noPrepaidZeroTotal = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidXml.Replace("<cbc:TaxInclusiveAmount>120.00", "<cbc:TaxInclusiveAmount>0.00").Replace("<cbc:PrepaidAmount>120.00</cbc:PrepaidAmount>", "")), new DateOnly(2026, 12, 9));
        check(paidCorrect.Complete && paidCorrect.Issues.Count == 0 && !paidWrong.Complete && paidWrong.Issues.Any(i => i.Rule == "BR-FR-CO-09"),
              "French already-paid invoices check amounts and require payment-date evidence");
        var paidForeignConflict = paidXml.Replace("<cbc:ProfileID>B2</cbc:ProfileID>", "<cbc:ProfileID>B2</cbc:ProfileID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>")
            .Replace("<cbc:TaxInclusiveAmount>120.00", "<cbc:TaxInclusiveAmount currencyID=\"USD\">130.00")
            .Replace("<cbc:PayableAmount>0.00", "<cbc:PayableAmount>5.00");
        var paidForeignResult = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidForeignConflict), new DateOnly(2026, 12, 9));
        check(!paidForeignResult.Complete && paidForeignResult.Issues.Count(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") == 1 &&
              paidForeignResult.Issues.Any(i => i.Message.Contains("zero", StringComparison.Ordinal)),
              "Already-paid zero-payable violations survive ambiguous currency without comparing unlike amounts");
        var paidWrongLocation = paidXml.Replace("<cbc:DueDate>2026-12-09</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-09</cbc:PaymentDueDate></cac:PaymentMeans>");
        var paidInvoiceWrongLocation = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidWrongLocation), new DateOnly(2026, 12, 9));
        var paidCreditMapped = paidWrongLocation.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2");
        var paidCreditResult = EInvoice.SDK.France.FrenchInvoice15PaidProcessSupplement.Check(Encoding.UTF8.GetBytes(paidCreditMapped), new DateOnly(2026, 12, 9));
        check(paidInvoiceWrongLocation.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error") && paidCreditResult.Complete && paidCreditResult.Issues.Count == 0,
              "Already-paid UBL checks use the syntax-specific due-date location");
        check(noPrepaidZeroTotal.Issues.Any(i => i.Rule == "BR-FR-CO-09" && i.Severity == "error"),
              "French already-paid invoices require an explicit prepaid amount even when the total is zero");
        var foreignCurrencyXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount></cac:TaxTotal><cbc:ID>INV-1</cbc:ID>");
        foreignCurrencyXml = foreignCurrencyXml.Replace("<cbc:DocumentCurrencyCode>", "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:DocumentCurrencyCode>");
        var extendedUnknownVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr")));
        var extendedVatBytes = Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr"));
        var accountingVatFacts = new EInvoice.SDK.France.FrenchAccountingVat15Evidence(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(extendedVatBytes)), 0, true);
        var evidencedAccountingVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts);
        var wrongAccountingVatHash = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { InputSha256 = new string('0', 64) });
        var wrongAccountingVatPosition = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { TaxTotalIndex = 1 });
        var rejectedAccountingVatFact = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(extendedVatBytes, accountingVatFacts with { IsAccountingVatTotal = false });
        check(evidencedAccountingVat.Complete && evidencedAccountingVat.Issues.Count == 0 && !wrongAccountingVatHash.Complete &&
              !wrongAccountingVatPosition.Complete && rejectedAccountingVatFact.Complete &&
              rejectedAccountingVatFact.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting VAT classification is explicitly bound to the exact UBL input and tax total");
        var unknownProfileVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>", "")));
        check(!extendedUnknownVat.Complete && !unknownProfileVat.Complete &&
              !extendedUnknownVat.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "An unidentified EUR tax total is not inferred to be VAT in extended or unknown profiles");
        var foreignCurrencyValid = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml));
        var foreignCurrencyMissing = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "").Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")));
        check(foreignCurrencyValid.Complete && foreignCurrencyValid.Issues.Count == 0 && foreignCurrencyMissing.Issues.Count(i => i.Rule == "BR-FR-CO-12") == 2,
              "French foreign-currency invoices require EUR accounting and VAT total");
        var nonVatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var vatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">1.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var extendedKnownVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr").Replace("</cac:TaxTotal>", vatSubtotal + "</cac:TaxTotal>")));
        check(extendedKnownVat.Complete && extendedKnownVat.Issues.Count == 0, "An explicitly identified extended-profile EUR VAT total remains assessable");
        var conflictingAccountingXml = Encoding.UTF8.GetString(extendedVatBytes).Replace("</cac:TaxTotal>", "</cac:TaxTotal><cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">1.00</cbc:TaxAmount>" + vatSubtotal + "</cac:TaxTotal>");
        var conflictingAccountingBytes = Encoding.UTF8.GetBytes(conflictingAccountingXml);
        var conflictingAccounting = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(conflictingAccountingBytes,
            accountingVatFacts with { InputSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(conflictingAccountingBytes)) });
        check(!conflictingAccounting.Complete, "Accounting VAT evidence cannot override a competing explicitly VAT-classified EUR total");
        var otherTaxOnlyLater = foreignCurrencyXml.Replace("</cac:TaxTotal>", nonVatSubtotal + "</cac:TaxTotal>");
        var mixedTax = foreignCurrencyXml.Replace("</cac:TaxTotal>", nonVatSubtotal + vatSubtotal + "</cac:TaxTotal>");
        var otherOnlyResult = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(otherTaxOnlyLater));
        var mixedTaxResult = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(mixedTax));
        var mixedAndMissingCode = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(mixedTax.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "")));
        var malformedCurrency = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(foreignCurrencyXml.Replace("currencyID=\"EUR\"", "")));
        var duplicateCodeAndNoVat = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(otherTaxOnlyLater.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode>")));
        check(otherOnlyResult.Complete && otherOnlyResult.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
              !mixedTaxResult.Complete && !mixedTaxResult.Issues.Any(i => i.Severity == "error") &&
              !mixedAndMissingCode.Complete && mixedAndMissingCode.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
              !malformedCurrency.Complete && !malformedCurrency.Issues.Any(i => i.Severity == "error") &&
              !duplicateCodeAndNoVat.Complete && duplicateCodeAndNoVat.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting-currency checks distinguish VAT from other taxes and retain independent findings");
        var mixedCurrencyComposite = new EInvoice.SDK.France.French15CompositeValidator(emptyInvoicePackage).CheckInvoice(Encoding.UTF8.GetBytes(mixedTax.Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "")), false, null);
        check(mixedCurrencyComposite.Outcome == "rejected" && mixedCurrencyComposite.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French composite retains a definite accounting-currency violation with ambiguous VAT selection");
        var unrelatedUsdTax = "<cac:TaxTotal><cbc:TaxAmount currencyID=\"USD\"><cbc:ID>malformed</cbc:ID></cbc:TaxAmount></cac:TaxTotal>";
        var ublOtherMalformed = foreignCurrencyXml.Replace("</cac:TaxTotal>", "</cac:TaxTotal>" + unrelatedUsdTax);
        var ublOtherMissingEuro = ublOtherMalformed.Replace("<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">10.00</cbc:TaxAmount></cac:TaxTotal>", "");
        var ublIndependentEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMalformed));
        var ublMissingEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMissingEuro));
        var ublUnknownCurrency = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ublOtherMissingEuro.Replace(" currencyID=\"USD\"", "")));
        check(ublIndependentEuro.Complete && ublIndependentEuro.Issues.Count == 0 && ublMissingEuro.Complete &&
              ublMissingEuro.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") && !ublUnknownCurrency.Complete &&
              !ublUnknownCurrency.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "French accounting-currency checks isolate EUR totals from other-currency values without assuming unknown currencies");
        const string ciiAccounting = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="EUR">1.00</a:TaxTotalAmount><a:TaxTotalAmount currencyID="EUR">2.00</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiOtherMalformed = ciiAccounting.Replace("<a:SpecifiedTradeSettlementHeaderMonetarySummation>", "<a:TaxCurrencyCode>EUR</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation>")
            .Replace("<a:TaxTotalAmount currencyID=\"EUR\">2.00</a:TaxTotalAmount>", "<a:TaxTotalAmount currencyID=\"USD\"><a:ID>malformed</a:ID></a:TaxTotalAmount>");
        var ciiOtherIndependent = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ciiOtherMalformed));
        check(ciiOtherIndependent.Complete && ciiOtherIndependent.Issues.Count == 0,
              "CII accounting-currency VAT is independent of malformed other-currency values");
        var ciiDuplicateEuro = EInvoice.SDK.France.FrenchInvoice15AccountingCurrencySupplement.Check(Encoding.UTF8.GetBytes(ciiAccounting));
        check(!ciiDuplicateEuro.Complete && ciiDuplicateEuro.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error"),
              "Ambiguous CII EUR VAT totals do not hide a missing accounting currency");
        var dueDateXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ProfileID>B1</cbc:ProfileID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DueDate>2026-12-09</cbc:DueDate><cbc:ID>INV-1</cbc:ID>");
        var dueDateRejected = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml));
        var advanceDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace(">380<", ">386<")));
        var alreadyPaidDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace(">B1<", ">B2<")));
        var ambiguousDueDate = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(dueDateXml.Replace("<cbc:ProfileID>B1</cbc:ProfileID>", "")));
        check(dueDateRejected.Issues.Any(i => i.Rule == "BR-FR-CO-07") && advanceDueDate.Complete && advanceDueDate.Issues.Count == 0 &&
              alreadyPaidDueDate.Complete && alreadyPaidDueDate.Issues.Count == 0 && !ambiguousDueDate.Complete,
              "French due-date rule applies advance and already-paid exceptions");
        var orderingWrongLocation = dueDateXml.Replace("<cbc:DueDate>2026-12-09</cbc:DueDate>", "<cac:PaymentMeans><cbc:PaymentDueDate>2026-12-09</cbc:PaymentDueDate></cac:PaymentMeans>");
        var orderingInvoice = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(orderingWrongLocation));
        var orderingCreditXml = orderingWrongLocation.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>").Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2").Replace("InvoiceTypeCode", "CreditNoteTypeCode");
        var orderingCredit = EInvoice.SDK.France.FrenchInvoice15DueDateSupplement.Check(Encoding.UTF8.GetBytes(orderingCreditXml));
        check(orderingInvoice.Complete && !orderingInvoice.Issues.Any(i => i.Rule == "BR-FR-CO-07") && orderingCredit.Issues.Any(i => i.Rule == "BR-FR-CO-07"),
              "Due-date ordering uses the UBL invoice and credit-note BT-9 mappings");
        foreach (var process in new[] { "B4", "S4", "M4" })
        foreach (var typeCode in new[] { "386", "500", "503" })
        {
            var processXml = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", $"<cbc:ProfileID>{process}</cbc:ProfileID><cbc:InvoiceTypeCode>{typeCode}</cbc:InvoiceTypeCode><cbc:ID>INV-1</cbc:ID>");
            var processResult = EInvoice.SDK.France.FrenchInvoice15ProcessTypeSupplement.Check(Encoding.UTF8.GetBytes(processXml));
            check(processResult.Complete && processResult.Issues.Any(i => i.Rule == "BR-FR-CO-08"), "French final process rejects advance invoice types");
            var ambiguousProcess = processXml.Replace($"<cbc:ProfileID>{process}</cbc:ProfileID>", $"<cbc:ProfileID>{process}</cbc:ProfileID><cbc:ProfileID>B1</cbc:ProfileID>");
            check(!EInvoice.SDK.France.FrenchInvoice15ProcessTypeSupplement.Check(Encoding.UTF8.GetBytes(ambiguousProcess)).Complete, "French process/type check rejects ambiguous context");
        }
        check(missingPartyFields.Complete && new[] { "BR-06", "BR-07", "BR-09", "BR-11" }.All(rule => missingPartyFields.Issues.Any(i => i.Rule == rule)),
            "French invoice requires seller and buyer legal names and postal countries");
        var partialIdentityXml = identityXml.Replace("INV-1", "invalid id").Replace("2026-12-10", "not-a-date");
        var partialIdentity = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(partialIdentityXml));
        check(!partialIdentity.Complete && partialIdentity.Issues.Any(i => i.Rule == "BR-FR-02"),
            "French identity retains an independently invalid identifier when its date is unreadable");
        var missingInvoiceIdentity = identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "").Replace("<cbc:IssueDate>2026-12-10</cbc:IssueDate>", "");
        var missingInvoiceIdentityIssues = EInvoice.SDK.France.FrenchInvoice15IdentitySupplement.Check(Encoding.UTF8.GetBytes(missingInvoiceIdentity)).Issues;
        check(missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-01") && missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-02") &&
                    missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-03") && missingInvoiceIdentityIssues.Any(i => i.Rule == "BR-05"),
            "French invoice validation requires a profile, number, issue date and currency");
        var identity = EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml));
        var offsetIdentity = EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("2026-12-10", "2026-12-10+14:00")));
        check(offsetIdentity is { InvoiceYear: 2026 }, "French duplicate identity preserves the stated UBL issue year with an offset");
        var deliveryContext = identityXml.Replace("</Invoice>", "<cac:InvoiceLine><cac:Delivery><cbc:ActualDeliveryDate>2026-12-01</cbc:ActualDeliveryDate></cac:Delivery></cac:InvoiceLine></Invoice>");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.HasDeliveryDateOrPeriod(Encoding.UTF8.GetBytes(identityXml)) == false &&
              EInvoice.SDK.France.FrenchInvoiceContext15.HasDeliveryDateOrPeriod(Encoding.UTF8.GetBytes(deliveryContext)) == true,
              "French business context detects mapped line delivery dates");
        var typeBound = identityXml.Replace("<cbc:IssueDate>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:IssueDate>");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(typeBound)) == "380" &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadDocumentType(Encoding.UTF8.GetBytes(typeBound.Replace("<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>381</cbc:InvoiceTypeCode>"))) is null,
              "French document-type extraction rejects ambiguous invoice types");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIssueDate(Encoding.UTF8.GetBytes(identityXml)) == new DateOnly(2026, 12, 10) &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIssueDate(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:IssueDate>2026-12-10</cbc:IssueDate>", "<cbc:IssueDate>2026-12-10</cbc:IssueDate><cbc:IssueDate>2026-12-11</cbc:IssueDate>"))) is null,
              "French issue date extraction rejects ambiguous invoice dates");
        check(identity is { InvoiceNumber: "INV-1", InvoiceYear: 2026, SellerSiren: "123456789" } &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("schemeID=\"0002\"", "schemeID=\"0009\""))) is null,
              "French duplicate identity requires a correctly sized explicit seller identifier");
        var siretIdentity = identityXml.Replace("schemeID=\"0002\">123456789", "schemeID=\"0009\">12345678900001");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(siretIdentity)) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(siretIdentity.Replace("12345678900001", "1234567890000x"))) is null,
              "French duplicate identity requires the legal SIREN, not a SIRET in its place");
        var identifiedParty = identityXml.Replace("<cac:PartyLegalEntity>", "<cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900001</cbc:ID></cac:PartyIdentification><cac:PartyLegalEntity>");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty)) is { SellerSiren: "123456789" } &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty.Replace("12345678900001", "98765432100001"))) is null &&
              EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identifiedParty.Replace("<cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID>", ""))) is null,
              "French duplicate identity accepts consistent seller identifiers and rejects conflicts");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV-1</cbc:ID><cbc:ID>INV-2</cbc:ID>"))) is null,
              "French duplicate identity rejects ambiguous invoice numbers");
        check(EInvoice.SDK.France.FrenchInvoiceContext15.ReadIdentity(Encoding.UTF8.GetBytes(identityXml.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV<cbc:ID>1</cbc:ID></cbc:ID>"))) is null,
              "French duplicate identity rejects mixed-content identifiers");
    }
}
