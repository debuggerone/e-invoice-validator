using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchFlow1PriceAdjustmentCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var cii = invoice.Syntax == InvoiceSyntax.CrossIndustryInvoice;
        var line = new InvoiceLine("1", "Consulting", 1m, "C62", 11m, 11m, "E", 0m, "VAT")
        { GrossUnitPrice = 10m, PriceDiscountAmount = 1m };
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with { Lines = [line] })));
        var adjustment = source.Descendants(cii ? ram + "AppliedTradeAllowanceCharge" : cac + "AllowanceCharge")
            .First(e => cii ? e.Parent?.Name == ram + "GrossPriceProductTradePrice" : e.Parent?.Name == cac + "Price");
        var flag = cii ? adjustment.Element(ram + "ChargeIndicator")!.Element(udt + "Indicator")! : adjustment.Element(cbc + "ChargeIndicator")!;
        flag.Value = "true";
        var amount = adjustment.Element(cii ? ram + "ActualAmount" : cbc + "Amount")!;
        var percentName = cii ? ram + "CalculationPercent" : cbc + "MultiplierFactorNumeric";
        var basisName = cii ? ram + "BasisAmount" : cbc + "BaseAmount";
        var reasonName = cii ? ram + "Reason" : cbc + "AllowanceChargeReason";
        if (cii)
        {
            amount.AddBeforeSelf(new XElement(percentName, "10"), new XElement(basisName, "10"));
            amount.AddAfterSelf(new XElement(reasonName, "Price charge"));
        }
        else
        {
            amount.AddBeforeSelf(new XElement(reasonName, "Price charge"), new XElement(percentName, "10"));
        }
        var bytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        var output = FrenchInvoice15Flow1Builder.Create(bytes, new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" });
        var result = XDocument.Parse(Encoding.UTF8.GetString(output.Xml));
        var mapped = result.Descendants(adjustment.Name).First(e => cii ? e.Parent?.Name == ram + "GrossPriceProductTradePrice" : e.Parent?.Name == cac + "Price");
        var mappedFlag = cii ? mapped.Element(ram + "ChargeIndicator")?.Element(udt + "Indicator") : mapped.Element(cbc + "ChargeIndicator");
        check((string?)mappedFlag == "false" && (string?)mapped.Element(amount.Name) == "-1" &&
            (string?)mapped.Element(percentName) == "-10" && (string?)mapped.Element(basisName) == "10" &&
            (string?)mapped.Element(reasonName) == "Price charge",
            "A single price charge maps to a negative allowance while retaining its basis, rate and reason");
        adjustment.Add(new XElement(cii ? ram + "ID" : cbc + "ID", "unmapped"));
        var rejected = false;
        try { FrenchInvoice15Flow1Builder.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" }); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "Unmapped price-charge metadata is not discarded during conversion");
    }
}
