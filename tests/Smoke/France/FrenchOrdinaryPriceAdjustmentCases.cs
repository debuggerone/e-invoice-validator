using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchOrdinaryPriceAdjustmentCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice, FrenchOrdinaryInvoiceReporting15Context context)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var cii = invoice.Syntax == InvoiceSyntax.CrossIndustryInvoice;
        var line = new InvoiceLine("1", "Consulting", 1m, "C62", 11m, 11m, "E", 0m, "VAT")
        { GrossUnitPrice = 10m, PriceDiscountAmount = 1m };
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with
        {
            Lines = [line], TaxSubtotals = [new InvoiceTaxSubtotal("E", 0m, 11m, 0m, "VAT", "VATEX-TEST")],
            Totals = new InvoiceTotals(11m, 11m, 0m, 11m, null, null, null, null, 11m)
        })));
        var adjustment = source.Descendants(cii ? ram + "AppliedTradeAllowanceCharge" : cac + "AllowanceCharge")
            .Single(e => cii ? e.Parent?.Name == ram + "GrossPriceProductTradePrice" : e.Parent?.Name == cac + "Price");
        var flag = cii ? adjustment.Element(ram + "ChargeIndicator")!.Element(udt + "Indicator")! : adjustment.Element(cbc + "ChargeIndicator")!;
        flag.Value = "true";
        FrenchOrdinaryInvoiceReporting15Result Map() => FrenchOrdinaryInvoiceReporting15.Create(
            Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), context);
        var mapped = Map();
        var price = mapped.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(mapped.Document.Xml)).Descendants("Price").SingleOrDefault();
        check(mapped.Complete && (string?)price?.Element("PriceAmount") == "11" &&
            (string?)price?.Element("AllowanceChargeBaseAmount") == "10" && (string?)price?.Element("AllowanceChargeAmount") == "-1",
            "An ordinary CII or UBL price charge maps to the signed reporting adjustment");

        var reason = new XElement(cii ? ram + "Reason" : cbc + "AllowanceChargeReason", "Special reason");
        adjustment.Add(reason);
        var withReason = Map();
        check(!withReason.Complete && withReason.Document is null, "A reporting price adjustment reason is not silently discarded");
        reason.Remove();
        adjustment.AddAfterSelf(new XElement(adjustment));
        var repeated = Map();
        check(!repeated.Complete && repeated.Document is null, "Repeated price adjustments are not silently collapsed in ordinary reporting");
        adjustment.ElementsAfterSelf(adjustment.Name).Single().Remove();
        var amount = adjustment.Element(cii ? ram + "ActualAmount" : cbc + "Amount")!;
        amount.Value = " 1 ";
        flag.Value = "1";
        var spaced = Map();
        var spacedPrice = spaced.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(spaced.Document.Xml)).Descendants("Price").SingleOrDefault();
        check(spaced.Complete && (string?)spacedPrice?.Element("AllowanceChargeAmount") == "-1",
            "Price adjustment XML whitespace and boolean 1 retain the signed charge");
        amount.Value = "1";
        flag.Value = "true";
        amount.SetAttributeValue("currencyID", "EUR");
        var matchingCurrency = Map();
        check(matchingCurrency.Complete, "An explicit adjustment currency matching the invoice is represented");
        amount.SetAttributeValue("currencyID", "USD");
        var wrongCurrency = Map();
        check(!wrongCurrency.Complete && wrongCurrency.Document is null, "A reporting price adjustment cannot change invoice currency");
    }
}
