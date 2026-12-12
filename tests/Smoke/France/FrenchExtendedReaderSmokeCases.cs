// Exercises extended invoice fields, grouped details, and contextual evidence.

using System.Text;

internal static class FrenchExtendedReaderSmokeCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string extendedCii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID></a:AssociatedDocumentLineDocument><a:SpecifiedLineTradeAgreement><a:NetPriceProductTradePrice><a:IncludedTradeTax><a:GrandTotalAmount>12.345678901234567890</a:GrandTotalAmount></a:IncludedTradeTax></a:NetPriceProductTradePrice><a:GrossPriceProductTradePrice><a:AppliedTradeAllowanceCharge><a:ChargeIndicator><u:Indicator>true</u:Indicator></a:ChargeIndicator><a:ActualAmount>2.50</a:ActualAmount></a:AppliedTradeAllowanceCharge></a:GrossPriceProductTradePrice></a:SpecifiedLineTradeAgreement></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var extensions = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(extendedCii));
        check(extensions.Lines.Count == 1 && extensions.Lines[0].TaxInclusiveNetPrices.Single() == "12.345678901234567890" &&
              extensions.Lines[0].PriceAdjustments.Single().ChargeIndicator == "true", "French EXTENDED reader preserves exact price and charge fields");
        var groupedExtendedCii = extendedCii.Replace("<a:LineID>1</a:LineID>", "<a:LineID>1</a:LineID><a:ParentLineID>0</a:ParentLineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode>")
            .Replace("<a:SpecifiedLineTradeAgreement>", "<a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:SpecifiedTaxRegistration><a:ID schemeID=\"VA\">FR123</a:ID></a:SpecifiedTaxRegistration></a:ItemSellerTradeParty>")
            .Replace("</a:SpecifiedLineTradeAgreement>", "</a:SpecifiedLineTradeAgreement><a:SpecifiedLineTradeSettlement><a:AdditionalReferencedDocument><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode><a:IssuerAssignedID>INV-1</a:IssuerAssignedID></a:AdditionalReferencedDocument><a:SpecifiedTradeSettlementLineMonetarySummation><a:TaxTotalAmount currencyID=\"EUR\">2.000</a:TaxTotalAmount><a:GrandTotalAmount currencyID=\"EUR\">12.000</a:GrandTotalAmount></a:SpecifiedTradeSettlementLineMonetarySummation></a:SpecifiedLineTradeSettlement>");
        var groupedCiiLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii)).Lines.Single();
        const string groupedExtendedUbl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV-1</cbc:ID><cac:InvoiceLine><cbc:ID>1</cbc:ID><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:DocumentStatusCode>GROUP</cbc:DocumentStatusCode></cac:InvoiceDocumentReference><cac:BillingReferenceLine><cbc:ID>0</cbc:ID></cac:BillingReferenceLine></cac:BillingReference><cac:DocumentReference><cbc:ID schemeID="AFL">INV-1</cbc:ID></cac:DocumentReference><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">2.000</cbc:TaxAmount></cac:TaxTotal><cac:Item><cac:ManufacturerParty><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:ManufacturerParty></cac:Item></cac:InvoiceLine></Invoice>""";
        var groupedUblLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("</cbc:ID></cac:DocumentReference>", "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>"))).Lines.Single();
        var ciiPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii.Replace("</a:SpecifiedLineTradeSettlement>", "<a:InvoiceReferencedDocument><a:IssuerAssignedID>OLD</a:IssuerAssignedID><a:FormattedIssueDateTime><q:DateTimeString xmlns:q=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" format=\"102\">20260101</q:DateTimeString></a:FormattedIssueDateTime></a:InvoiceReferencedDocument></a:SpecifiedLineTradeSettlement>"))).Lines.Single();
        var ublPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>"))).Lines.Single();
        var ublSameIdPriorLine = EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl.Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>"))).Lines.Single();
        var sameIdGroupedCorrection = groupedExtendedUbl.Replace("<cbc:ID>INV-1</cbc:ID><cac:InvoiceLine>", "<cbc:ID>INV-1</cbc:ID><cbc:ProfileID>S9</cbc:ProfileID><cbc:InvoiceTypeCode>389</cbc:InvoiceTypeCode><cac:InvoiceLine>")
            .Replace("<cac:BillingReferenceLine><cbc:ID>0</cbc:ID></cac:BillingReferenceLine>", "")
            .Replace("<cac:DocumentReference>", "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-01-01</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:DocumentReference>");
        var sameIdGroupStructure = EInvoice.SDK.France.FrenchMultiSeller15Structure.Check(Encoding.UTF8.GetBytes(sameIdGroupedCorrection));
        check(groupedCiiLine.LineSubtype == "GROUP" && groupedCiiLine.ParentLineId == "0" && groupedCiiLine.AflReferenceIds.Single() == "INV-1" &&
              groupedCiiLine.SellerVatIds.Single() == "FR123" && groupedCiiLine.LineTaxAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("2.000", "EUR") &&
              groupedCiiLine.LineGrossAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("12.000", "EUR") &&
              groupedUblLine.LineSubtype == "GROUP" && groupedUblLine.ParentLineId == "0" && groupedUblLine.AflReferenceIds.Single() == "INV-1" &&
              groupedUblLine.SellerVatIds.Single() == "FR123" && groupedUblLine.LineTaxAmounts.Single() == new EInvoice.SDK.France.French15LexicalAmount("2.000", "EUR") && groupedUblLine.LineGrossAmounts.Count == 0,
              "French extended reader preserves mapped group fields and exact tax amounts without inventing UBL gross amounts");
        check(EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedCii.Replace("<a:TypeCode>130</a:TypeCode>", "<a:TypeCode>916</a:TypeCode>"))).Lines.Single().AflReferenceIds.Count == 0 &&
              EInvoice.SDK.France.French15ExtendedReader.Read(Encoding.UTF8.GetBytes(groupedExtendedUbl)).Lines.Single().AflReferenceIds.Count == 0,
              "French extended reader does not classify unqualified supporting references as invoiced objects");
        check(ciiPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("OLD", "20260101", "102") &&
              ublPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("OLD", "2026-01-01", null) &&
              ublSameIdPriorLine.PriorInvoiceReferences.Single() == new EInvoice.SDK.France.French15PriorInvoiceReference("INV-1", "2026-01-01", null),
              "French extended reader preserves line-level prior invoice references without including the current invoice");
        check(sameIdGroupStructure.Complete && sameIdGroupStructure.Issues.Any(i => i.Rule == "BR-FR-BD-02"),
              "French group structure distinguishes a same-ID prior invoice from group metadata");
        var negativeCharge = EInvoice.SDK.France.FrenchInvoice15AmountSupplement.Check(Encoding.UTF8.GetBytes(extendedCii.Replace(">2.50<", ">-2.500001<")));
        check(negativeCharge.Issues.Any(i => i.Rule == "BR-FR-DEC-03"), "French item-price charge checks the allowed sign and precision");
        var context = EInvoice.SDK.France.FrenchInvoiceContext15.Check(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 10), true);
        var missingContext = EInvoice.SDK.France.FrenchInvoiceContext15.Check(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10), null);
        check(context.Complete && context.Issues.Any(i => i.Rule == "BR-FR-CO-01") && context.Issues.Any(i => i.Rule == "BR-FR-CO-02") && !missingContext.Complete,
              "French contextual checks require external date and duplicate evidence");
    }
}
