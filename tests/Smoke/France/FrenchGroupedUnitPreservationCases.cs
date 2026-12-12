using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;

namespace SmokeCases.France;

internal static class FrenchGroupedUnitPreservationCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var inputLine = new InvoiceLine("2", "Consulting", 2m, "C62", 100m, 100m, "E", 0m, "VAT", PriceBaseQuantity: 2m, PriceBaseUnitCode: "C62");
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with { ProcessId = "S8", Lines = [inputLine] })));
        var root = source.Root!;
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
        group.Element(cac + "Item")!.AddBeforeSelf(new XElement(cac + "TaxTotal", new XElement(cbc + "TaxAmount", new XAttribute("currencyID", "EUR"), "0")));
        detail.AddBeforeSelf(group);
        var bytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        var units = FrenchGroupedUnitInvoiceBuilder15.Create(bytes, new Dictionary<string, string> { ["1"] = "100" });
        var result = XDocument.Parse(Encoding.UTF8.GetString(units.Single().Xml));
        var mapped = result.Descendants(cac + "InvoiceLine").Single();
        var names = mapped.Elements().Select(element => element.Name).ToArray();
        check((string?)mapped.Element(cbc + "TaxPointDate") == "2026-12-04" &&
            (string?)mapped.Element(cbc + "FreeOfChargeIndicator") == "false" &&
            Array.IndexOf(names, cbc + "TaxPointDate") < Array.IndexOf(names, cbc + "AccountingCost") &&
            Array.IndexOf(names, cbc + "AccountingCost") < Array.IndexOf(names, cbc + "FreeOfChargeIndicator") &&
            (string?)mapped.Element(cac + "Price")?.Element(cbc + "BaseQuantity") == "2" &&
            (string?)mapped.Element(cac + "Price")?.Element(cbc + "BaseQuantity")?.Attribute("unitCode") == "C62",
            "Grouped UBL unit invoices retain selected line facts and the source price basis in schema order");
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
        var split = FrenchGroupedUnitInvoiceBuilder15.Create(Encoding.UTF8.GetBytes(bidirectional.ToString(SaveOptions.DisableFormatting)),
            new Dictionary<string, string> { ["1"] = "100", ["3"] = "-100" });
        check(split.Count == 2 && split.All(unit => (string?)XDocument.Parse(Encoding.UTF8.GetString(unit.Xml)).Root?.Element(cbc + "TaxPointDate") == "2026-12-03"),
            "Both bidirectional UBL unit invoices retain the shared tax point date");
        var pointDate = detail.Element(cbc + "TaxPointDate")!;
        pointDate.AddAfterSelf(new XElement(pointDate));
        var rejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), new Dictionary<string, string> { ["1"] = "100" }); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "A duplicate selected UBL line tax date is not silently discarded");
    }
}
