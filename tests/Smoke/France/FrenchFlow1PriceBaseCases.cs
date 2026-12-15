using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;

namespace SmokeCases.France;

internal static class FrenchFlow1PriceBaseCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var line = new InvoiceLine("1", "Consulting", 2m, "C62", 10m, 10m, "E", 0m, "VAT", PriceBaseQuantity: 2m, PriceBaseUnitCode: "C62")
        { GrossUnitPrice = 20m, HasSeparateGrossPriceBase = true, GrossPriceBaseQuantity = 4m, GrossPriceBaseUnitCode = "C62" };
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with { Lines = [line] })));
        var gross = source.Descendants(ram + "GrossPriceProductTradePrice").Single();
        gross.Element(ram + "ChargeAmount")!.Remove();
        var net = source.Descendants(ram + "NetPriceProductTradePrice").Single();
        net.Element(ram + "ChargeAmount")!.SetAttributeValue("currencyID", "EUR");
        byte[] Bytes() => Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        XElement MappedGross() => XDocument.Parse(Encoding.UTF8.GetString(FrenchInvoice15Flow1Builder.Create(Bytes(),
            new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" }).Xml))
            .Descendants(ram + "GrossPriceProductTradePrice").Single();
        bool Rejected()
        {
            try { MappedGross(); return false; }
            catch (InvalidDataException) { return true; }
        }
        var mapped = MappedGross();
        check((string?)mapped.Element(ram + "ChargeAmount") == "20" &&
            (string?)mapped.Element(ram + "ChargeAmount")?.Attribute("currencyID") == "EUR" &&
            (string?)mapped.Element(ram + "BasisQuantity") == "4" &&
            (string?)mapped.Element(ram + "BasisQuantity")?.Attribute("unitCode") == "C62",
            "BR-FR-MAP-21 flow 1 preserves the gross basis and the effective net price when filling a missing CII gross amount");
        gross.Element(ram + "BasisQuantity")!.Value = "1";
        net.Element(ram + "BasisQuantity")!.Value = "3";
        net.Element(ram + "ChargeAmount")!.Value = "1";
        check(Rejected(), "A non-terminating CII price-base conversion is rejected without rounding");
        net.Element(ram + "ChargeAmount")!.Value = "0";
        check((string?)MappedGross().Element(ram + "ChargeAmount") == "0", "Zero remains exact across price bases");
        gross.Element(ram + "BasisQuantity")!.SetAttributeValue("unitCode", "KGM");
        check(Rejected(), "Different gross and net price-base units are not silently combined");
        gross.Element(ram + "BasisQuantity")!.SetAttributeValue("unitCode", "C62");
        net.Element(ram + "BasisQuantity")!.Value = "2";
        gross.Element(ram + "BasisQuantity")!.Value = "1";
        net.Element(ram + "ChargeAmount")!.Value = "0.12345678901234567890123456789";
        check((string?)MappedGross().Element(ram + "ChargeAmount") == "0.061728394506172839450617283945",
            "A terminating price is rebased without decimal rounding");
        net.Element(ram + "BasisQuantity")!.Value = "3";
        net.Element(ram + "ChargeAmount")!.Value = "0";
        gross.Element(ram + "BasisQuantity")!.Remove();
        mapped = MappedGross();
        check((string?)mapped.Element(ram + "BasisQuantity") == "3" &&
            (string?)mapped.Element(ram + "BasisQuantity")?.Attribute("unitCode") == "C62",
            "An absent gross basis inherits the complete net basis");
        net.Element(ram + "BasisQuantity")!.Remove();
        net.Element(ram + "ChargeAmount")!.Value = "7";
        gross.Add(new XElement(ram + "BasisQuantity", new XAttribute("unitCode", "C62"), "2"));
        check((string?)MappedGross().Element(ram + "ChargeAmount") == "14",
            "An omitted net basis uses the billed unit and a quantity of one");
    }
}
