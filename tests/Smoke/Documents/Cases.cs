// Checks invoice parsing, conversion and arithmetic consistency.

using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Rendering;
using EInvoice.Validation;

namespace SmokeCases.Documents;

internal static class Cases
{
    private const string Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private const string Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    private static byte[] Bytes(string value) => System.Text.Encoding.UTF8.GetBytes(value);
    internal const string UblInvoice = """
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"
                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>
          <cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-12-09</cbc:IssueDate><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
          <cac:AccountingSupplierParty><cac:Party><cbc:EndpointID schemeID="0088">1234567890123</cbc:EndpointID><cac:PartyLegalEntity><cbc:RegistrationName>Seller</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty>
          <cac:AccountingCustomerParty><cac:Party><cac:PartyLegalEntity><cbc:RegistrationName>Buyer</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty>
          <cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:InvoicedQuantity unitCode="C62">2</cbc:InvoicedQuantity><cbc:LineExtensionAmount currencyID="EUR">20.00</cbc:LineExtensionAmount><cac:Item><cbc:Name>Service</cbc:Name><cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:PriceAmount currencyID="EUR">10.00</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
          <cac:TaxTotal><cbc:TaxAmount currencyID="EUR">3.80</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount currencyID="EUR">20.00</cbc:TaxableAmount><cbc:TaxAmount currencyID="EUR">3.80</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>
          <cac:LegalMonetaryTotal><cbc:LineExtensionAmount currencyID="EUR">20.00</cbc:LineExtensionAmount><cbc:TaxExclusiveAmount currencyID="EUR">20.00</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount currencyID="EUR">23.80</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="EUR">23.80</cbc:PayableAmount></cac:LegalMonetaryTotal>
        </Invoice>
        """;

    public static int Run(Action<bool, string> check)
    {
        var parsed = InvoiceXml.Read(Bytes(UblInvoice));
        check(parsed.Succeeded && parsed.Document?.Syntax == InvoiceSyntax.UblInvoice, "Invoice model reads UBL Invoice");
        check(!InvoiceXml.Read(Bytes(UblInvoice.Replace("20.00", "20,00", StringComparison.Ordinal))).Succeeded,
            "Invoice model rejects locale-formatted XML decimal values");
        check(!InvoiceXml.Read(Bytes(UblInvoice.Replace("2026-12-09", "12/09/2026", StringComparison.Ordinal))).Succeeded,
            "Invoice model rejects non-lexical UBL date values");
        var document = parsed.Document!;
        check(document.Seller?.Name == "Seller" && document.Buyer?.Name == "Buyer", "Invoice model maps supplier and customer");
        check(document.Lines is [{ Quantity: 2m, UnitPrice: 10m, NetAmount: 20m }], "Invoice model maps line values");
        check(document is { Totals.PayableAmount: 23.80m, TaxSubtotals: [{ Percent: 19m }] }, "Invoice model maps totals and tax");

        var roundTrip = InvoiceXml.Read(InvoiceXml.Write(document));
        check(roundTrip.Succeeded && roundTrip.Document is { Id: "INV-1", Lines.Count: 1, Totals.PayableAmount: 23.80m },
            "UBL serialization preserves modeled fields");
        var addressed = document with
        {
            TaxAccountingCurrencyCode = "USD",
            TaxAccountingAmount = 4.12m,
            BuyerAccountingReference = "GL-7",
            PaymentTerms = "Pay within 30 days",
            PurchaseOrderReference = "PO-123",
            SalesOrderReference = "SO-123",
            ContractReference = "CTR-42",
            DespatchAdviceReference = "DES-42",
            ReceivingAdviceReference = "REC-42",
            ReferencedInvoiceId = "INV-ORIGINAL",
            ReferencedInvoiceDate = new DateOnly(2026, 11, 1),
            DeliveryDate = new DateOnly(2026, 12, 8),
            PeriodStart = new DateOnly(2026, 12, 1),
            PeriodEnd = new DateOnly(2026, 12, 7),
            Seller = document.Seller! with
            {
                PartyLocalId = "CRED-5",
                PartyGlobalId = "1234567890123",
                PartyGlobalScheme = "0088",
                TradingName = "Example Trading",
                LegalInformation = "Registered office Berlin",
                CompanyId = "HRB123",
                CompanyScheme = "0088",
                ContactName = "Customer service",
                ContactTelephone = "+49301234",
                ContactEmail = "billing@example.test",
                Street = "Main Street 1",
                AdditionalStreet = "Suite 2",
                ThirdAddressLine = "Building 3",
                City = "Berlin",
                PostalCode = "10115",
                Region = "Berlin",
                CountryCode = "DE"
            }
        };
        var addressedXml = InvoiceXml.Write(addressed);
        var addressedConversion = InvoiceConverter.Convert(addressedXml, InvoiceSyntax.CrossIndustryInvoice);
        check(addressedConversion.Succeeded && InvoiceXml.Read(addressedConversion.Xml!).Document is { TaxAccountingCurrencyCode: "USD", TaxAccountingAmount: 4.12m, BuyerAccountingReference: "GL-7", PaymentTerms: "Pay within 30 days", PurchaseOrderReference: "PO-123", SalesOrderReference: "SO-123", ContractReference: "CTR-42", DespatchAdviceReference: "DES-42", ReceivingAdviceReference: "REC-42", ReferencedInvoiceId: "INV-ORIGINAL", DeliveryDate: not null } addressedResult && addressedResult.ReferencedInvoiceDate == addressed.ReferencedInvoiceDate && addressedResult.DeliveryDate == addressed.DeliveryDate && addressedResult.PeriodStart == addressed.PeriodStart && addressedResult.PeriodEnd == addressed.PeriodEnd && addressedResult.Seller == addressed.Seller,
            "Conversion preserves mapped postal address fields");
        var paid = document with
        {
            Payment = new("30", "DE89370400440532013000", "COBADEFFXXX"),
            PaymentReference = "PAY-123"
        };
        var paidXml = InvoiceXml.Write(paid);
        var paymentConversion = InvoiceConverter.Convert(paidXml, InvoiceSyntax.CrossIndustryInvoice);
        check(!paymentConversion.Succeeded && paymentConversion.Losses.Any(x => x.Contains("not necessarily an IBAN", StringComparison.Ordinal)),
            "UBL account mapping to CII requires explicit acceptance");
        var allowedPayment = InvoiceConverter.Convert(paidXml, InvoiceSyntax.CrossIndustryInvoice, allowLossy: true);
        check(allowedPayment.Succeeded && InvoiceXml.Read(allowedPayment.Xml!).Document is { PaymentReference: "PAY-123" } paidResult && paidResult.Payment == paid.Payment,
            "Accepted payment mapping preserves account values");
        var lineAdjustment = new InvoiceAdjustment(false, 2m, 20m, 10m, "95", "Line discount", null, null, null);
        var adjustedLine = document with
        {
            Lines = [document.Lines[0] with { Adjustments = [lineAdjustment], PriceBaseQuantity = 100m, PriceBaseUnitCode = "C62", ItemDetail = "Description", SellerItemId = "SKU-1", BuyerItemId = "BUY-1", StandardItemId = "1234567890123", StandardItemScheme = "0160", PurchaseOrderLineId = "PO-LINE-1", LineNote = "Line note", OriginCountryCode = "DE", BuyerAccountingReference = "LINE-GL-1", PeriodStart = new DateOnly(2026, 12, 1), PeriodEnd = new DateOnly(2026, 12, 2), Classifications = [new InvoiceItemClassification("12345678", "STI", "1")] }]
        };
        var adjustedLineConversion = InvoiceConverter.Convert(InvoiceXml.Write(adjustedLine), InvoiceSyntax.CrossIndustryInvoice);
        check(adjustedLineConversion.Succeeded && InvoiceXml.Read(adjustedLineConversion.Xml!).Document is { Lines: [{ PriceBaseQuantity: 100m, PriceBaseUnitCode: "C62", ItemDetail: "Description", SellerItemId: "SKU-1", BuyerItemId: "BUY-1", StandardItemId: "1234567890123", StandardItemScheme: "0160", PurchaseOrderLineId: "PO-LINE-1", LineNote: "Line note", OriginCountryCode: "DE", BuyerAccountingReference: "LINE-GL-1" } line] } && line.PeriodStart == new DateOnly(2026, 12, 1) && line.PeriodEnd == new DateOnly(2026, 12, 2) && line.Adjustments?.SequenceEqual([lineAdjustment]) == true && line.Classifications?.SequenceEqual([new InvoiceItemClassification("12345678", "STI", "1")]) == true,
            "Conversion preserves line allowances");
        var adjusted = document with
        {
            Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "95", "Discount", "S", 19m, "VAT")]
        };
        var adjustedConversion = InvoiceConverter.Convert(InvoiceXml.Write(adjusted), InvoiceSyntax.CrossIndustryInvoice);
        check(adjustedConversion.Succeeded && InvoiceXml.Read(adjustedConversion.Xml!).Document?.Adjustments.SequenceEqual(adjusted.Adjustments) == true,
            "Conversion preserves document allowances and tax categories");
        var exempt = document with
        {
            TaxSubtotals = [document.TaxSubtotals[0] with { ExemptionReasonCode = "VATEX-EU-132", ExemptionReason = "Exempt supply" }]
        };
        var exemptConversion = InvoiceConverter.Convert(InvoiceXml.Write(exempt), InvoiceSyntax.CrossIndustryInvoice);
        check(exemptConversion.Succeeded && InvoiceXml.Read(exemptConversion.Xml!).Document?.TaxSubtotals[0] is { ExemptionReasonCode: "VATEX-EU-132", ExemptionReason: "Exempt supply" },
            "Conversion preserves VAT exemption reason and code");
        var peppol = UblInvoice.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ProfileID>urn:fdc:peppol.eu:2017:poacc:billing:01:1.0</cbc:ProfileID><cbc:ID>INV-1</cbc:ID>", StringComparison.Ordinal);
        check(!InvoiceConverter.Convert(Bytes(peppol), InvoiceSyntax.CrossIndustryInvoice).Succeeded,
            "Conversion does not silently reuse the Peppol UBL profile for CII");
        var conversion = InvoiceConverter.Convert(Bytes(UblInvoice), InvoiceSyntax.CrossIndustryInvoice);
        check(conversion.Succeeded && InvoiceXml.Read(conversion.Xml!).Document?.Syntax == InvoiceSyntax.CrossIndustryInvoice,
            "Loss-aware UBL to CII conversion");

        const string precisionLoss = "/Invoice/InvoiceLine/InvoicedQuantity (numeric value rounded to decimal precision)";
        var preciseUbl = UblInvoice.Replace(">2</cbc:InvoicedQuantity>", ">2.00000000000000000000000000001</cbc:InvoicedQuantity>", StringComparison.Ordinal);
        var preciseRead = InvoiceXml.Read(Bytes(preciseUbl));
        check(preciseRead.Succeeded && preciseRead.UnsupportedPaths.Contains(precisionLoss),
            "UBL reader reports the exact path of a decimal precision loss");
        var preciseRefused = InvoiceConverter.Convert(Bytes(preciseUbl), InvoiceSyntax.CrossIndustryInvoice);
        check(!preciseRefused.Succeeded && preciseRefused.Xml is null && preciseRefused.Losses.Contains(precisionLoss),
            "Conversion refuses a rounded XML decimal by default");
        var preciseAllowed = InvoiceConverter.Convert(Bytes(preciseUbl), InvoiceSyntax.CrossIndustryInvoice, allowLossy: true);
        check(preciseAllowed.Succeeded && preciseAllowed.Losses.Contains(precisionLoss),
            "Explicitly lossy conversion reports the rounded XML decimal");
        var exactUbl = UblInvoice.Replace(">2</cbc:InvoicedQuantity>", ">2.0000000000000000000000000000000000000000</cbc:InvoicedQuantity>", StringComparison.Ordinal);
        var exactRead = InvoiceXml.Read(Bytes(exactUbl));
        check(exactRead.Succeeded && !exactRead.UnsupportedPaths.Any(x => x.Contains("numeric value rounded", StringComparison.Ordinal))
            && InvoiceConverter.Convert(Bytes(exactUbl), InvoiceSyntax.CrossIndustryInvoice).Succeeded,
            "Exactly representable long decimals do not produce a precision loss");

        var ambiguousRegistration = UblInvoice.Replace("<cac:PartyLegalEntity><cbc:RegistrationName>Seller</cbc:RegistrationName></cac:PartyLegalEntity>",
            "<cac:PartyTaxScheme><cbc:CompanyID>DE123456789</cbc:CompanyID></cac:PartyTaxScheme><cac:PartyLegalEntity><cbc:RegistrationName>Seller</cbc:RegistrationName></cac:PartyLegalEntity>", StringComparison.Ordinal);
        check(!InvoiceConverter.Convert(Bytes(ambiguousRegistration), InvoiceSyntax.CrossIndustryInvoice).Succeeded,
            "Conversion refuses a tax registration that is not identified as VAT");
        var withExtension = UblInvoice.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV-1</cbc:ID><cbc:DocumentDescription>keep me</cbc:DocumentDescription>", StringComparison.Ordinal);
        var extensionRead = InvoiceXml.Read(Bytes(withExtension));
        check(extensionRead.UnsupportedPaths.Contains("/Invoice/DocumentDescription"), "Reader reports unsupported UBL fields");
        var foreignAmountCurrency = InvoiceXml.Read(Bytes(UblInvoice.Replace(
            "<cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>",
            "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode>", StringComparison.Ordinal)));
        check(foreignAmountCurrency.UnsupportedPaths.Contains("/Invoice/InvoiceLine/LineExtensionAmount/@currencyID"),
            "Reader reports amount currencies that differ from the document currency");
        var refused = InvoiceConverter.Convert(Bytes(withExtension), InvoiceSyntax.CrossIndustryInvoice);
        check(!refused.Succeeded && refused.Xml is null && refused.Losses.Count == 1, "Converter refuses silent data loss");
        var explicitlyLossy = InvoiceConverter.Convert(Bytes(withExtension), InvoiceSyntax.CrossIndustryInvoice, allowLossy: true);
        check(explicitlyLossy.Succeeded && explicitlyLossy.Losses.Count == 1, "Converter reports explicitly accepted data loss");

        var cii = $"""
            <rsm:CrossIndustryInvoice xmlns:rsm="{Cii}" xmlns:ram="{Ram}" xmlns:udt="{Udt}">
              <rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>
              <rsm:ExchangedDocument><ram:ID>CII-1</ram:ID><ram:TypeCode>380</ram:TypeCode><ram:IssueDateTime><udt:DateTimeString format="102">20261209</udt:DateTimeString></ram:IssueDateTime></rsm:ExchangedDocument>
              <rsm:SupplyChainTradeTransaction>
                <ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedTradeProduct><ram:Name>Service</ram:Name></ram:SpecifiedTradeProduct><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>10.00</ram:ChargeAmount></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode="C62">2</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent></ram:ApplicableTradeTax><ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>20.00</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem>
                <ram:ApplicableHeaderTradeAgreement><ram:SellerTradeParty><ram:Name>Seller</ram:Name></ram:SellerTradeParty><ram:BuyerTradeParty><ram:Name>Buyer</ram:Name></ram:BuyerTradeParty></ram:ApplicableHeaderTradeAgreement><ram:ApplicableHeaderTradeDelivery/>
                <ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode><ram:ApplicableTradeTax><ram:CalculatedAmount>3.80</ram:CalculatedAmount><ram:BasisAmount>20.00</ram:BasisAmount><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent></ram:ApplicableTradeTax><ram:SpecifiedTradeSettlementHeaderMonetarySummation><ram:LineTotalAmount>20.00</ram:LineTotalAmount><ram:TaxBasisTotalAmount>20.00</ram:TaxBasisTotalAmount><ram:TaxTotalAmount currencyID="EUR">3.80</ram:TaxTotalAmount><ram:GrandTotalAmount>23.80</ram:GrandTotalAmount><ram:DuePayableAmount>23.80</ram:DuePayableAmount></ram:SpecifiedTradeSettlementHeaderMonetarySummation></ram:ApplicableHeaderTradeSettlement>
              </rsm:SupplyChainTradeTransaction>
            </rsm:CrossIndustryInvoice>
            """;
        var ciiRead = InvoiceXml.Read(Bytes(cii));
        check(ciiRead.Succeeded && ciiRead.Document is { Id: "CII-1", Lines: [{ NetAmount: 20m }] },
            "Invoice model reads CII amounts and lines");
        var ciiCredit = ciiRead.Document! with { TypeCode = "381" };
        var ciiCreditXml = InvoiceJson.PrepareXml(InvoiceJson.Read(JsonCases.Input(ciiCredit)));
        check(InvoiceXml.Read(ciiCreditXml).Document is { Syntax: InvoiceSyntax.CrossIndustryInvoice, TypeCode: "381",
                Lines: [{ NetAmount: 20m }], Totals.PayableAmount: 23.80m },
            "JSON preparation preserves the credit note type and booked amounts in CII XML");
        var preciseCii = cii.Replace("<ram:RateApplicablePercent>19</ram:RateApplicablePercent>",
            "<ram:RateApplicablePercent>19.00000000000000000000000000001</ram:RateApplicablePercent>", StringComparison.Ordinal);
        var preciseCiiRead = InvoiceXml.Read(Bytes(preciseCii));
        check(preciseCiiRead.Succeeded && preciseCiiRead.UnsupportedPaths.Any(x =>
            x.Contains("/RateApplicablePercent (numeric value rounded to decimal precision)", StringComparison.Ordinal)),
            "CII reader reports decimal precision loss at the affected element");
        check(!InvoiceConverter.Convert(Bytes(preciseCii), InvoiceSyntax.UblInvoice).Succeeded,
            "CII conversion refuses a rounded XML decimal by default");

        var ciiWithLineTaxAmounts = cii.Replace(
            "<ram:ApplicableTradeTax><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent></ram:ApplicableTradeTax>",
            "<ram:ApplicableTradeTax><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent><ram:BasisAmount>20.00</ram:BasisAmount><ram:CalculatedAmount>3.80</ram:CalculatedAmount></ram:ApplicableTradeTax>",
            StringComparison.Ordinal);
        var ciiLossRead = InvoiceXml.Read(Bytes(ciiWithLineTaxAmounts));
        check(ciiLossRead.UnsupportedPaths.Contains("/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem/SpecifiedLineTradeSettlement/ApplicableTradeTax/BasisAmount"),
            "Reader reports CII line-tax values not represented by the model");
        check(ciiLossRead.UnsupportedPaths.Contains("/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem/SpecifiedLineTradeSettlement/ApplicableTradeTax/CalculatedAmount")
            && !InvoiceConverter.Convert(Bytes(ciiWithLineTaxAmounts), InvoiceSyntax.UblInvoice).Succeeded,
            "Converter refuses to discard CII line-tax amounts");
        var invalidCiiDate = cii.Replace("20261209", "invalid", StringComparison.Ordinal);
        check(!InvoiceXml.Read(Bytes(invalidCiiDate)).Succeeded, "CII parser rejects invalid dates");
        var duplicateId = UblInvoice.Replace("<cbc:ID>INV-1</cbc:ID>", "<cbc:ID>INV-1</cbc:ID><cbc:ID>INV-2</cbc:ID>", StringComparison.Ordinal);
        check(!InvoiceConverter.Convert(Bytes(duplicateId), InvoiceSyntax.CrossIndustryInvoice).Succeeded,
            "Conversion refuses duplicate singleton fields");
        var rounding = UblInvoice.Replace("<cbc:PayableAmount currencyID=\"EUR\">23.80</cbc:PayableAmount>",
            "<cbc:PayableRoundingAmount currencyID=\"EUR\">0.01</cbc:PayableRoundingAmount><cbc:PayableAmount currencyID=\"EUR\">23.81</cbc:PayableAmount>", StringComparison.Ordinal);
        var roundingConversion = InvoiceConverter.Convert(Bytes(rounding), InvoiceSyntax.CrossIndustryInvoice);
        check(roundingConversion.Succeeded && roundingConversion.Xml is not null &&
            InvoiceXml.Read(roundingConversion.Xml).Document is { Totals.PayableRoundingAmount: 0.01m, Totals.PayableAmount: 23.81m },
            "Conversion preserves payable rounding and payable amount");
        var missingCategory = UblInvoice.Replace("<cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent>", "<cbc:Percent>19</cbc:Percent>", StringComparison.Ordinal);
        check(!InvoiceConverter.Convert(Bytes(missingCategory), InvoiceSyntax.CrossIndustryInvoice).Succeeded,
            "Conversion detects modeled values omitted by target serialization");
        var attachment = new PdfAttachment("factur-x.xml", "text/xml", "Alternative", Bytes(cii));
        var metadata = new HybridPdfMetadata("factur-x.xml", "EN 16931", "1.0", "INVOICE");
        var presentation = HybridInvoicePresentation.Resolve("de-DE", "compact");
        check(presentation.Culture.Name == "de-DE" && presentation.Design == HybridInvoiceDesign.Compact,
            "Hybrid presentation accepts a named culture and design");
        var readOptions = HybridInvoiceReadOptions.Resolve("3U", "GERMANY");
        check(readOptions.Level == PdfA3Level.U && readOptions.Jurisdiction == HybridInvoiceJurisdiction.Germany &&
            HybridInvoiceReadOptions.Resolve() == new HybridInvoiceReadOptions(PdfA3Level.B, HybridInvoiceJurisdiction.FacturX),
            "Hybrid reading and comparison share explicit selections and backward-compatible defaults");
        var badReadOptions = false;
        try { _ = HybridInvoiceReadOptions.Resolve("3b", "unknown"); }
        catch (ArgumentException) { badReadOptions = true; }
        check(badReadOptions, "Hybrid read options reject an unknown jurisdiction");
        var badDesign = false;
        try { _ = HybridInvoicePresentation.Resolve(null, "1"); }
        catch (ArgumentException) { badDesign = true; }
        check(badDesign, "Hybrid presentation rejects numeric enum values");
        var pdf = Bytes("%PDF-test");
        var hybrid = new HybridInvoiceReader(new FakeBackend(new([attachment], metadata)), new FakePdfA(true));
        check(hybrid.Read(pdf).Succeeded, "Hybrid reader accepts a single XML with matching metadata and verified PDF/A");
        var originalPdf = (byte[])pdf.Clone();
        var guardedPdfA = new MatchingPdfA(originalPdf);
        var mutatingReader = new HybridInvoiceReader(new MutatingBackend(new([attachment], metadata)), guardedPdfA);
        check(mutatingReader.Read(pdf).Succeeded && pdf.AsSpan().SequenceEqual(originalPdf) && guardedPdfA.Matched,
            "Hybrid reader validates the original PDF snapshot when a backend mutates its input");
        var german = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var html = InvoiceHtmlRenderer.RenderXml(Bytes(UblInvoice), german);
        check(html.Succeeded && html.Html!.Contains("23,80", StringComparison.Ordinal) &&
            html.Html!.Contains("Seller", StringComparison.Ordinal) && html.Html!.Contains("Tax breakdown", StringComparison.Ordinal) &&
            html.Html!.Contains("<th scope=\"col\">", StringComparison.Ordinal) && html.Html!.Contains("@media print", StringComparison.Ordinal),
            "HTML renders UBL business details, localized amounts, table headers and print styling");
        check(html.Html == InvoiceHtmlRenderer.RenderXml(Bytes(UblInvoice), german).Html,
            "HTML rendering is deterministic for identical input and culture");
        var creditXml = InvoiceXml.Write(document with { Syntax = InvoiceSyntax.UblCreditNote, TypeCode = "381" });
        check(InvoiceHtmlRenderer.RenderXml(creditXml).Html?.Contains("<h1>Credit note</h1>", StringComparison.Ordinal) == true,
            "HTML labels a UBL credit note");
        var decorated = document with
        {
            Id = "<script>alert('x')</script>\u202e",
            SupportingDocuments = [new InvoiceSupportingDocument("A-1", "Evidence", "https://example.test/a", null, null, null),
                new InvoiceSupportingDocument("A-2", "Embedded", null, [1, 2, 3], "application/pdf", "proof.pdf")],
            Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "95", "Discount", "S", 19m, "VAT")]
        };
        var safeHtml = InvoiceHtmlRenderer.RenderXml(InvoiceXml.Write(decorated));
        var safeText = System.Net.WebUtility.HtmlDecode(safeHtml.Html ?? "");
        check(safeHtml.Succeeded && !safeHtml.Html!.Contains("<script>", StringComparison.Ordinal) &&
            !safeHtml.Html!.Contains("href=", StringComparison.Ordinal) && safeText.Contains("[U+202E]", StringComparison.Ordinal) &&
            safeHtml.Html!.Contains("Allowance", StringComparison.Ordinal) && safeHtml.Html!.Contains("proof.pdf", StringComparison.Ordinal) &&
            safeHtml.Omissions.Any(x => x.Contains("binary content (3 bytes)", StringComparison.Ordinal)) &&
            safeHtml.Omissions.Any(x => x.Contains("bidirectional", StringComparison.Ordinal)),
            "HTML escapes document content, keeps locations inert and reports binary and control omissions");
        var omittedHtml = InvoiceHtmlRenderer.RenderXml(Bytes(withExtension));
        check(omittedHtml.Succeeded && omittedHtml.Omissions.Any(x => x.Contains("/Invoice/DocumentDescription", StringComparison.Ordinal)) &&
            omittedHtml.Html!.Contains("/Invoice/DocumentDescription", StringComparison.Ordinal), "HTML reports unsupported source paths");
        var ciiHtml = InvoiceHtmlRenderer.RenderXml(Bytes(cii), german);
        var hybridHtml = InvoiceHtmlRenderer.RenderHybrid(pdf, hybrid, german);
        check(ciiHtml.Succeeded && ciiHtml.Html!.Contains("CII-1", StringComparison.Ordinal) && ciiHtml.Html == hybridHtml.Html &&
            hybridHtml.Omissions.Any(x => x.Contains("Original PDF pages", StringComparison.Ordinal)),
            "Hybrid rendering uses the exact extracted CII and matches XML rendering");
        check(InvoiceHtmlRenderer.RenderXml(ciiCreditXml).Html?.Contains("<h1>Credit note</h1>", StringComparison.Ordinal) == true &&
            InvoiceHtmlRenderer.RenderXml(Bytes(ciiWithLineTaxAmounts)).Omissions.Any(x => x.Contains("/ApplicableTradeTax/BasisAmount", StringComparison.Ordinal)),
            "HTML labels CII credit notes and reports unmodeled CII tax details");
        check(!InvoiceHtmlRenderer.RenderHybrid(pdf, new HybridInvoiceReader(new FakeBackend(new([attachment], metadata)), new FakePdfA(false))).Succeeded &&
            !InvoiceHtmlRenderer.RenderXml(Bytes("<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>" + UblInvoice)).Succeeded &&
            !InvoiceHtmlRenderer.RenderXml(Bytes(UblInvoice.Replace("INV-1", new string('x', 262_145), StringComparison.Ordinal))).Succeeded,
            "HTML rejects failed hybrid verification, unsafe XML and oversized fields");
        var hybridWriter = new HybridInvoiceWriter(new FakeWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            _ => new Result(Array.Empty<Issue>(), true));
        check(hybridWriter.Write(pdf, Bytes(cii), "EN 16931").Succeeded, "Hybrid writer requires and rechecks validated CII");
        var mutableValidation = new HybridInvoiceWriter(new FakeWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            candidate => { candidate[0] ^= 1; return new Result(Array.Empty<Issue>(), true); });
        check(!mutableValidation.Write(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Hybrid writer rejects a validator that changes the XML it was given");
        var mutableEmbedding = new HybridInvoiceWriter(new MutatingWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            _ => new Result(Array.Empty<Issue>(), true));
        check(!mutableEmbedding.Write(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Hybrid writer rejects an embedding adapter that changes the invoice bytes");
        var comparison = new HybridInvoiceComparer(hybrid, new HybridInvoiceTextExtractor(_ => "Invoice number: CII-1", System.Globalization.CultureInfo.InvariantCulture)).Compare(pdf);
        check(comparison.PdfSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf)).ToLowerInvariant() &&
            comparison.XmlSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Bytes(cii))).ToLowerInvariant() &&
            comparison.Fields.Any(x => x.Field == "invoice.id" && x.Status == HybridFieldComparisonStatus.Match),
            "Hybrid comparison binds its field evidence to the exact PDF and extracted XML");
        var failedComparison = new HybridInvoiceComparer(new HybridInvoiceReader(new FakeBackend(new([attachment], metadata)), new FakePdfA(false)),
            new HybridInvoiceTextExtractor(_ => "Invoice number: CII-1", System.Globalization.CultureInfo.InvariantCulture)).Compare(pdf);
        check(failedComparison.HasInconclusiveFields && failedComparison.PdfSha256 == comparison.PdfSha256 && failedComparison.XmlSha256 is null,
            "Hybrid comparison retains only PDF identity if independent PDF/A validation fails");
        check(HybridInvoiceComparer.CompareFields(new InvoiceDocument(), new Dictionary<string, IReadOnlyList<string>>()).HasInconclusiveFields,
            "An empty field comparison is inconclusive");
        var proprietary = ciiRead.Document! with { Payment = new InvoicePayment("30", "Ab 12", null), PaymentAccountIsProprietary = true };
        var proprietaryComparison = HybridInvoiceComparer.CompareFields(proprietary,
            new Dictionary<string, IReadOnlyList<string>> { ["payment.account"] = ["ab12"] });
        check(proprietaryComparison.Fields.Single(x => x.Field == "payment.account").Status == HybridFieldComparisonStatus.Mismatch,
            "Proprietary account identifiers do not receive IBAN case and whitespace normalization");
        check(new ExistingPdfHybridIssuer(new FakeConverter(false), hybridWriter).Issue(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Existing PDF issuer passes converted PDF through the hybrid writer");
        check(!new ExistingPdfHybridIssuer(new FakeConverter(true), hybridWriter).Issue(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Existing PDF issuer rejects failed conversion");
        var checkedConverter = new FakeLayoutConverter(false);
        check(new ExistingPdfHybridIssuer(checkedConverter, hybridWriter).Issue(pdf, Bytes(cii), "EN 16931").Succeeded && checkedConverter.Called,
            "Existing PDF issuance verifies the final embedded PDF layout evidence");
        check(!new ExistingPdfHybridIssuer(new FakeLayoutConverter(true), hybridWriter).Issue(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Existing PDF issuance withholds output when final layout evidence fails");
        var boundedWriter = new HybridInvoiceWriter(new FakeWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            _ => new Result(Array.Empty<Issue>(), true), new HybridPdfLimits { InvoiceXmlLimits = new InvoiceReadLimits(MaxBytes: 16) });
        check(!boundedWriter.Write(pdf, Bytes(cii), "EN 16931").Succeeded,
            "Hybrid writer applies the configured invoice parsing limit before validation");
        var profileMismatch = new HybridInvoiceWriter(new FakeWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            _ => new Result(Array.Empty<Issue>(), true));
        check(!profileMismatch.Write(pdf, Bytes(cii), "BASIC").Succeeded, "Hybrid writer rejects mismatched profile metadata");
        var failedRules = new HybridInvoiceWriter(new FakeWriter(), new FakeBackend(new([attachment], metadata)), new FakePdfA(true),
            _ => new Result([new Issue("rules", "error", "invalid")], true));
        check(!failedRules.Write(pdf, Bytes(cii), "EN 16931").Succeeded, "Hybrid writer rejects failed invoice rules");
        var unvalidatedIssue = InvoiceIssuer.IssueValidated(Bytes(cii), new Result([new Issue("rules", "error", "invalid")], true),
            new HybridInvoiceGenerator(hybridWriter), "EN 16931", [], [], System.Globalization.CultureInfo.InvariantCulture, HybridInvoiceDesign.Classic);
        check(!unvalidatedIssue.Succeeded && unvalidatedIssue.Issues.Any(issue => issue.Stage == "rules"),
            "Issuer refuses externally rejected XML before rendering");
        const string veraReport = "<report><jobs><job><validationReport profileName=\"PDF/A-3b validation profile\" isCompliant=\"true\"/></job></jobs><batchSummary totalJobs=\"1\" failedToParse=\"0\" encrypted=\"0\" outOfMemory=\"0\" veraExceptions=\"0\"><validationReports compliant=\"1\" nonCompliant=\"0\" failedJobs=\"0\">1</validationReports></batchSummary></report>";
        check(VeraPdfValidator.ParseReport(veraReport) is { Complete: true, IsConformant: true }, "veraPDF adapter accepts complete PDF/A-3b report");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("PDF/A-3b", "PDF/A-3B", StringComparison.Ordinal)) is { Complete: true, IsConformant: true }, "veraPDF adapter accepts historic uppercase profile labels");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("isCompliant=\"true\"", "isCompliant=\"false\"", StringComparison.Ordinal).Replace("compliant=\"1\" nonCompliant=\"0\"", "compliant=\"0\" nonCompliant=\"1\"", StringComparison.Ordinal)) is { Complete: true, IsConformant: false }, "veraPDF adapter reports complete nonconformance");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("PDF/A-3b", "PDF/A-1b", StringComparison.Ordinal)) is { Complete: false }, "veraPDF adapter rejects wrong PDF/A profile");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("PDF/A-3b", "PDF/A-3a", StringComparison.Ordinal), "3a") is { Complete: true, IsConformant: true }, "veraPDF adapter accepts explicitly selected PDF/A-3a");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("PDF/A-3b", "PDF/A-3u", StringComparison.Ordinal), "3u") is { Complete: true, IsConformant: true }, "veraPDF adapter accepts explicitly selected PDF/A-3u");
        check(VeraPdfValidator.ParseReport(veraReport.Replace("failedToParse=\"0\"", "failedToParse=\"1\"", StringComparison.Ordinal)) is { Complete: false }, "veraPDF adapter rejects incomplete validation");
        var validXmp = Bytes("<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:fx=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\"><rdf:Description fx:DocumentType=\"INVOICE\" fx:DocumentFileName=\"factur-x.xml\" fx:ConformanceLevel=\"EN 16931\" fx:Version=\"1.0\"/></rdf:RDF>");
        check(QpdfHybridBackend.ReadMetadata(validXmp) == metadata, "qpdf backend reads Factur-X XMP attributes");
        var updatedXmp = QpdfHybridWriter.UpdateMetadata(validXmp, "BASIC");
        check(QpdfHybridBackend.ReadMetadata(updatedXmp) == new HybridPdfMetadata("factur-x.xml", "BASIC", "1.0", "INVOICE"), "qpdf writer updates template XMP profile");
        foreach (var profile in new[] { "MINIMUM", "BASIC WL", "BASIC", "EN 16931", "EXTENDED", "XRECHNUNG" })
        {
            var expectedName = profile == "XRECHNUNG" ? "xrechnung.xml" : "factur-x.xml";
            var expectedVersion = profile == "XRECHNUNG" ? "3p0" : "1.0";
            check(QpdfHybridBackend.ReadMetadata(QpdfHybridWriter.UpdateMetadata(validXmp, profile)) ==
                new HybridPdfMetadata(expectedName, profile, expectedVersion, "INVOICE"), "Hybrid XMP selection: " + profile);
        }
        var duplicateXmp = Bytes(System.Text.Encoding.UTF8.GetString(validXmp).Replace("</rdf:RDF>", "<rdf:Description fx:Version=\"1.0\"/></rdf:RDF>", StringComparison.Ordinal));
        var rejectedDuplicateXmp = false;
        try
        {
            _ = QpdfHybridWriter.UpdateMetadata(duplicateXmp, "BASIC");
        }
        catch (InvalidDataException) { rejectedDuplicateXmp = true; }
        check(rejectedDuplicateXmp, "qpdf writer rejects ambiguous XMP placeholders");
        var rejectedDuplicateMetadata = false;
        try
        {
            _ = QpdfHybridBackend.ReadMetadata(duplicateXmp);
        }
        catch (InvalidDataException) { rejectedDuplicateMetadata = true; }
        check(rejectedDuplicateMetadata, "qpdf reader rejects duplicate XMP fields even when their values match");
        var mixedXmp = Bytes(System.Text.Encoding.UTF8.GetString(validXmp)
            .Replace("xmlns:fx=", "xmlns:legacy=\"urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#\" xmlns:fx=", StringComparison.Ordinal)
            .Replace("fx:Version=", "legacy:Version=", StringComparison.Ordinal));
        var rejectedMixedXmp = false;
        try
        {
            _ = QpdfHybridBackend.ReadMetadata(mixedXmp);
        }
        catch (InvalidDataException) { rejectedMixedXmp = true; }
        check(rejectedMixedXmp, "qpdf reader rejects mixed hybrid XMP namespaces");
        var rejectedMixedWriterXmp = false;
        try
        {
            _ = QpdfHybridWriter.UpdateMetadata(mixedXmp, "BASIC");
        }
        catch (InvalidDataException) { rejectedMixedWriterXmp = true; }
        check(rejectedMixedWriterXmp, "qpdf writer rejects mixed hybrid XMP namespaces");
        check(HybridProfiles.DefaultRelationship("MINIMUM") == "Data" && HybridProfiles.DefaultRelationship("BASIC WL") == "Data",
            "Hybrid writer uses Data for the reduced profiles");
        check(!HybridProfiles.IsAllowedRelationship("MINIMUM", "Alternative") && HybridProfiles.IsAllowedRelationship("EN 16931", "Alternative"),
            "Hybrid reader rejects an incompatible reduced-profile relationship");
        var bogusIccRejected = false;
        try
        {
            _ = PdfA3TemplateGenerator.Create(new byte[128], "MINIMUM");
        }
        catch (ArgumentException) { bogusIccRejected = true; }
        check(bogusIccRejected, "PDF/A template generation rejects invalid ICC headers");
        var metadataMismatch = new HybridPdfMetadata("factur-x.xml", "BASIC", "1.0", "INVOICE");
        check(!new HybridInvoiceReader(new FakeBackend(new([attachment], metadataMismatch)), new FakePdfA(true)).Read(pdf).Succeeded,
            "Hybrid reader rejects a metadata and guideline mismatch");
        var ambiguous = new HybridInvoiceReader(new FakeBackend(new([attachment, attachment], metadata)), new FakePdfA(true));
        check(!ambiguous.Read(pdf).Succeeded, "Hybrid reader rejects ambiguous invoice attachments");
        var invalidPdfa = new HybridInvoiceReader(new FakeBackend(new([attachment], metadata)), new FakePdfA(false));
        check(!invalidPdfa.Read(pdf).Succeeded, "Hybrid reader rejects failed PDF/A validation");
        var wrongMedia = attachment with
        {
            MediaType = "application/xml"
        };
        check(!new HybridInvoiceReader(new FakeBackend(new([wrongMedia], metadata)), new FakePdfA(true)).Read(pdf).Succeeded,
            "Hybrid reader rejects non-Factur-X invoice media types");
        var unsafeAttachment = attachment with
        {
            FileName = "../factur-x.xml"
        };
        check(!new HybridInvoiceReader(new FakeBackend(new([unsafeAttachment], metadata)), new FakePdfA(true)).Read(pdf).Succeeded,
            "Hybrid reader rejects attachment paths");
        var badXml = attachment with
        {
            Content = Bytes("<broken")
        };
        check(!new HybridInvoiceReader(new FakeBackend(new([badXml], metadata)), new FakePdfA(true)).Read(pdf).Succeeded,
            "Hybrid reader rejects malformed XML");
        var tooSmall = new HybridPdfLimits(MaxAttachmentBytes: 4);
        check(!new HybridInvoiceReader(new FakeBackend(new([attachment], metadata)), new FakePdfA(true), tooSmall).Read(pdf).Succeeded,
            "Hybrid reader rejects oversized attachments");
        var companion = new PdfAttachment("note.txt", "text/plain", "Data", [1, 2]);
        var totalBytes = attachment.Content.Length + companion.Content.Length;
        var attachmentLimits = new HybridPdfLimits(MaxAttachmentBytes: attachment.Content.Length, MaxTotalAttachmentBytes: totalBytes);
        var exactTotal = new HybridInvoiceReader(new FakeBackend(new([attachment, companion], metadata)), new FakePdfA(true), attachmentLimits);
        var overTotal = new HybridInvoiceReader(new FakeBackend(new([attachment, companion], metadata)), new FakePdfA(true),
            attachmentLimits with { MaxTotalAttachmentBytes = totalBytes - 1 });
        check(exactTotal.Read(pdf).Succeeded && !overTotal.Read(pdf).Succeeded,
            "Hybrid attachment limits include invoice XML and separate attachments at the exact total boundary");
        var ciiRoundTrip = InvoiceXml.Read(InvoiceXml.Write(ciiRead.Document!));
        check(ciiRoundTrip.Succeeded && ciiRoundTrip.Document is { Totals.PayableAmount: 23.80m }, "CII serialization preserves modeled totals");

        check(InvoiceArithmetic.Check(parsed.Document!).Count == 0, "Arithmetic checks accept consistent totals");
        var pricedLine = document.Lines[0] with
        {
            Quantity = 2m,
            UnitPrice = 100m,
            PriceBaseQuantity = 10m,
            PriceBaseUnitCode = "C62",
            NetAmount = 18m,
            Adjustments = [lineAdjustment]
        };
        var pricedDocument = document with
        {
            Lines = [pricedLine]
        };
        check(!InvoiceArithmetic.Check(pricedDocument).Any(x => x.Rule == "INV-ARITH-009"), "Line arithmetic includes base quantity and allowances");
        check(InvoiceArithmetic.Check(pricedDocument with
        {
            Lines = [pricedLine with { NetAmount = 19m }]
        }).Any(x => x.Rule == "INV-ARITH-009"),
            "Line arithmetic detects a wrong net amount");
        var calculated = InvoiceCalculator.Calculate(document with
        {
            Lines =
            [
                new InvoiceLine("1", "Standard", 2m, "C62", 100m, null, "S", 19m),
                new InvoiceLine("2", "Reduced", 1m, "C62", 50m, null, "S", 7m)
            ],
            Adjustments = [new InvoiceAdjustment(false, null, 200m, 5m, null, "Discount", "S", 19m, "VAT")],
            TaxSubtotals = [],
            Totals = null
        });
        check(calculated.Lines[0].NetAmount == 200m && calculated.Totals is
            { LineExtensionAmount: 250m, TaxExclusiveAmount: 240m, TaxAmount: 39.60m,
              TaxInclusiveAmount: 279.60m, PayableAmount: 279.60m } &&
              calculated.TaxSubtotals.Count == 2 && calculated.Adjustments[0].Amount == 10m && InvoiceArithmetic.Check(calculated).Count == 0,
            "Invoice calculator applies document discounts to the matching tax group");
        var calculatedCredit = InvoiceCalculator.Calculate(calculated with { TypeCode = "381" });
        check(calculatedCredit.Totals?.PayableAmount == 279.60m,
            "Credit note calculation preserves the caller's amount sign convention");
        var issuer = new InvoiceIssuer(new EInvoice.SDK.EInvoiceSdk(new ProfileRuleRegistry([])), new HybridInvoiceGenerator(hybridWriter));
        var refusedBookedAmount = false;
        try
        {
            issuer.Issue(calculated with { Syntax = InvoiceSyntax.CrossIndustryInvoice, TypeCode = "380", Lines =
                [calculated.Lines[0] with { NetAmount = 199m }, calculated.Lines[1]] }, "version", "EN 16931", [], [],
                System.Globalization.CultureInfo.InvariantCulture, HybridInvoiceDesign.Classic);
        }
        catch (ArgumentException) { refusedBookedAmount = true; }
        check(refusedBookedAmount, "Issuer refuses to replace a supplied booked line amount");
        var changedTotal = document with
        {
            Totals = document.Totals! with
            {
                PayableAmount = 24m
            }
        };
        check(InvoiceArithmetic.Check(changedTotal).Any(x => x.Rule == "INV-ARITH-004"), "Arithmetic checks detect payable mismatch");
        var changedTax = document with
        {
            TaxSubtotals = [document.TaxSubtotals[0] with { TaxAmount = 4m }]
        };
        check(InvoiceArithmetic.Check(changedTax).Any(x => x.Rule == "INV-ARITH-002"), "Arithmetic checks detect subtotal mismatch");

        const string selfBillingSpec = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:selfbilling:3.0";
        const string selfBillingProcess = "urn:fdc:peppol.eu:2017:poacc:selfbilling:01:1.0";
        foreach (var (syntax, type) in new[] { (InvoiceSyntax.UblInvoice, "389"), (InvoiceSyntax.UblCreditNote, "261") })
        {
            var selfBilled = document with { Syntax = syntax, CustomizationId = selfBillingSpec, ProcessId = selfBillingProcess, TypeCode = type,
                Seller = new InvoiceParty("Seller", "seller", "0088"), Buyer = new InvoiceParty("Buyer", "buyer", "0002") };
            var selfBillingRoundTrip = InvoiceXml.Read(InvoiceXml.Write(selfBilled));
            check(selfBillingRoundTrip.Succeeded && selfBillingRoundTrip.Document is { } sb && sb.Syntax == syntax && sb.TypeCode == type &&
                sb.CustomizationId == selfBillingSpec && sb.ProcessId == selfBillingProcess && sb.Seller?.EndpointId == "seller" && sb.Buyer?.EndpointId == "buyer",
                "Self-billing UBL round trip preserves profile, type and seller/buyer roles");
        }
        var unsafeXml = "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>" + UblInvoice;
        check(!InvoiceXml.Read(Bytes(unsafeXml)).Succeeded, "Invoice model rejects DTD and external entity input");
        check(!InvoiceXml.Read(Bytes(new string(' ', 40_000_001))).Succeeded, "Invoice model enforces byte limit");
        return 62;
    }

    private sealed class FakeBackend(HybridPdfContents contents) : IHybridPdfBackend
    {
        public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits) => contents;
    }

    private sealed class MutatingBackend(HybridPdfContents contents) : IHybridPdfBackend
    {
        public HybridPdfContents Read(byte[] pdf, HybridPdfLimits limits)
        {
            pdf[0] ^= 1;
            return contents;
        }
    }

    private sealed class MatchingPdfA(byte[] expected) : IPdfAValidator
    {
        public bool Matched { get; private set; }
        public PdfAValidationResult Validate(byte[] pdf)
        {
            Matched = pdf.AsSpan().SequenceEqual(expected);
            return new(true, Matched, Array.Empty<string>());
        }
    }

    private sealed class FakeWriter : IHybridPdfWriter
    {
        public byte[] Embed(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel, HybridPdfLimits limits) => sourcePdf;
    }

    private sealed class MutatingWriter : IHybridPdfWriter
    {
        public byte[] Embed(byte[] sourcePdf, byte[] invoiceXml, string conformanceLevel, HybridPdfLimits limits)
        {
            invoiceXml[0] ^= 1;
            return sourcePdf;
        }
    }

    private sealed class FakePdfA(bool valid) : IPdfAValidator
    {
        public PdfAValidationResult Validate(byte[] pdf) => new(true, valid, Array.Empty<string>());
    }
    private sealed class FakeConverter(bool fail) : IPdfA3Converter
    {
        public byte[] Convert(byte[] sourcePdf) => fail ? throw new InvalidDataException() : sourcePdf;
    }

    private sealed class FakeLayoutConverter(bool fail) : IPdfA3Converter, IPdfLayoutVerifier
    {
        public bool Called { get; private set; }
        public byte[] Convert(byte[] sourcePdf) => sourcePdf;
        public void VerifyPreservedLayout(byte[] sourcePdf, byte[] resultPdf)
        {
            Called = true;
            if (fail) throw new InvalidDataException("Layout differs.");
        }
    }
}
