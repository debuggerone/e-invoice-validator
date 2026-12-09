using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Documents;

internal static class Cases
{
    private const string Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private const string Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    private static byte[] Bytes(string value) => System.Text.Encoding.UTF8.GetBytes(value);
    private const string UblInvoice = """
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"
                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:ProfileID>urn:fdc:peppol.eu:2017:poacc:billing:01:1.0</cbc:ProfileID>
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
        var conversion = InvoiceConverter.Convert(Bytes(UblInvoice), InvoiceSyntax.CrossIndustryInvoice);
        check(conversion.Succeeded && InvoiceXml.Read(conversion.Xml!).Document?.Syntax == InvoiceSyntax.CrossIndustryInvoice,
            "Loss-aware UBL to CII conversion");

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
        var ciiRoundTrip = InvoiceXml.Read(InvoiceXml.Write(ciiRead.Document!));
        check(ciiRoundTrip.Succeeded && ciiRoundTrip.Document is { Totals.PayableAmount: 23.80m }, "CII serialization preserves modeled totals");

        check(InvoiceArithmetic.Check(parsed.Document!).Count == 0, "Arithmetic checks accept consistent totals");
        var changedTotal = document with { Totals = document.Totals! with { PayableAmount = 24m } };
        check(InvoiceArithmetic.Check(changedTotal).Any(x => x.Rule == "INV-ARITH-004"), "Arithmetic checks detect payable mismatch");
        var changedTax = document with { TaxSubtotals = [document.TaxSubtotals[0] with { TaxAmount = 4m }] };
        check(InvoiceArithmetic.Check(changedTax).Any(x => x.Rule == "INV-ARITH-002"), "Arithmetic checks detect subtotal mismatch");

        var unsafeXml = "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>"+UblInvoice;
        check(!InvoiceXml.Read(Bytes(unsafeXml)).Succeeded, "Invoice model rejects DTD and external entity input");
        check(!InvoiceXml.Read(Bytes(new string(' ', 40_000_001))).Succeeded, "Invoice model enforces byte limit");
        return 16;
    }
}
