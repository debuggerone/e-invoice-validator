using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchOrdinaryMapCoverageCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice, FrenchOrdinaryInvoiceReporting15Context context)
    {
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var cii = invoice.Syntax == InvoiceSyntax.CrossIndustryInvoice;
        static byte[] Bytes(XDocument doc) => Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
        if (!cii)
        {
            var unsupportedSource = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice)));
            unsupportedSource.Root!.Add(new XElement(cbc + "DocumentDescription", "private-field-value"));
            var unsupportedBytes = Bytes(unsupportedSource);
            var ordinary = FrenchOrdinaryInvoiceReporting15.Create(unsupportedBytes, context);
            var projection14 = FrenchReporting14VatProjection.Create(unsupportedBytes);
            check(!ordinary.Complete && ordinary.Document is null && ordinary.Issues.Any(issue =>
                    issue.Rule == "BR-FR-MAP-UNSUPPORTED" && issue.Location == "/Invoice/DocumentDescription" &&
                    !issue.Message.Contains("private-field-value", StringComparison.Ordinal)),
                "Ordinary reporting identifies an unsupported invoice path without exposing its value");
            check(!projection14.Complete && projection14.TaxSubTotals.Count == 0 && projection14.Issues.Any(issue =>
                    issue.Rule == "BR-FR-MAP-UNSUPPORTED" && issue.Location == "/Invoice/DocumentDescription"),
                "French 1.4 VAT projection identifies an unsupported invoice path");
        }
        var notesSource = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice)));
        var line = notesSource.Descendants(cii ? ram + "IncludedSupplyChainTradeLineItem" : cac + "InvoiceLine").Single();
        if (cii)
        {
            var document = line.Element(ram + "AssociatedDocumentLineDocument")!;
            document.Add(new XElement(ram + "IncludedNote", new XElement(ram + "Content", "  first  "), new XElement(ram + "SubjectCode", "AAB")),
                new XElement(ram + "IncludedNote", new XElement(ram + "Content", "second"), new XElement(ram + "SubjectCode", "REG")));
        }
        else
        {
            line.Element(cbc + "ID")!.AddAfterSelf(new XElement(cbc + "Note", "#AAB#  first  "), new XElement(cbc + "Note", "#REG#second"));
        }
        var mapped = FrenchOrdinaryInvoiceReporting15.Create(Bytes(notesSource), context);
        var output = mapped.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(mapped.Document.Xml));
        if (!mapped.Complete) Console.Error.WriteLine("Ordinary note fixture: " + System.Text.Json.JsonSerializer.Serialize(mapped.Issues));
        var notes = output?.Descendants("Line").Single().Elements("Note").ToArray() ?? [];
        check(mapped.Complete && notes.Length == 2 && (string?)notes[0].Element("Code") == "AAB" &&
            (string?)notes[0].Element("Comment") == "  first  " && (string?)notes[1].Element("Code") == "REG" &&
            (string?)notes[1].Element("Comment") == "second", "Ordinary reporting retains repeated line notes, subjects and whitespace");
        var badNote = cii ? line.Descendants(ram + "IncludedNote").Last() : line.Elements(cbc + "Note").Last();
        badNote.SetAttributeValue("unknown", "unmapped");
        var unsupportedNote = FrenchOrdinaryInvoiceReporting15.Create(Bytes(notesSource), context);
        check(!unsupportedNote.Complete && unsupportedNote.Document is null, "Unknown line-note metadata cannot disappear");

        var deliverySource = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice)));
        var sourceLine = deliverySource.Descendants(cii ? ram + "IncludedSupplyChainTradeLineItem" : cac + "InvoiceLine").Single();
        XElement location;
        if (cii)
        {
            location = new XElement(ram + "ShipToTradeParty", new XElement(ram + "GlobalID", new XAttribute("schemeID", "0088"), "123"));
            sourceLine.Element(ram + "SpecifiedLineTradeDelivery")!.Add(location);
        }
        else
        {
            location = new XElement(cac + "DeliveryLocation", new XElement(cbc + "ID", new XAttribute("schemeID", "0088"), "123"));
            sourceLine.Add(new XElement(cac + "Delivery", location));
        }
        var noCountry = FrenchOrdinaryInvoiceReporting15.Create(Bytes(deliverySource), context);
        var address = cii ? new XElement(ram + "PostalTradeAddress", new XElement(ram + "CountryID", "FR")) :
            new XElement(cac + "Address", new XElement(cac + "Country", new XElement(cbc + "IdentificationCode", "FR")));
        location.Add(address);
        var withCountry = FrenchOrdinaryInvoiceReporting15.Create(Bytes(deliverySource), context);
        if (!withCountry.Complete) Console.Error.WriteLine("Ordinary delivery fixture: " + System.Text.Json.JsonSerializer.Serialize(withCountry.Issues));
        var delivered = withCountry.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(withCountry.Document.Xml));
        check(!noCountry.Complete && withCountry.Complete &&
            (string?)delivered?.Descendants("Line").Single().Element("Delivery")?.Element("Location")?.Element("LineOne") == "-" &&
            !delivered!.Descendants("Line").Single().Element("Delivery")!.Descendants("ID").Any(),
            "Line location exclusion requires a source country and preserves the mapped address");
        address.AddFirst(new XElement(cii ? ram + "LineTwo" : cbc + "AdditionalStreetName", "Second line"));
        var extraAddress = FrenchOrdinaryInvoiceReporting15.Create(Bytes(deliverySource), context);
        check(!extraAddress.Complete && extraAddress.Document is null, "A second line-delivery address line is not discarded");

        var simple = new InvoiceAdjustment(false, 1m, null, null, null, null, null, null, null);
        var adjustedLine = invoice.Lines[0] with { Adjustments = [simple], NetAmount = 99m };
        var adjustedInvoice = invoice with
        {
            Lines = [adjustedLine], TaxSubtotals = [new InvoiceTaxSubtotal("E", 0m, 99m, 0m, "VAT", "VATEX-TEST")],
            Totals = new InvoiceTotals(99m, 99m, 0m, 99m, null, null, null, null, 99m)
        };
        var plain = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(adjustedInvoice), context);
        var plainXml = plain.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(plain.Document.Xml));
        var adjustment = plainXml?.Descendants("Line").Single().Element("AllowanceCharge");
        check(plain.Complete && (string?)adjustment?.Attribute("ChargeIndicator") == "false" && (string?)adjustment?.Element("Amount") == "1",
            "An ordinary line allowance maps to the available reporting amount and indicator");
        var documentAllowance = new InvoiceAdjustment(false, 1m, null, null, null, null, "E", 0m, "VAT");
        var documentAdjusted = invoice with
        {
            Adjustments = [documentAllowance], TaxSubtotals = [new InvoiceTaxSubtotal("E", 0m, 99m, 0m, "VAT", "VATEX-TEST")],
            Totals = new InvoiceTotals(100m, 99m, 0m, 99m, 1m, null, null, null, 99m)
        };
        var headerAllowance = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(documentAdjusted), context);
        var headerXml = headerAllowance.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(headerAllowance.Document.Xml));
        var headerAdjustment = headerXml?.Descendants("Invoice").Single().Element("AllowanceCharge");
        var headerReason = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(documentAdjusted with
        { Adjustments = [documentAllowance with { Reason = "Special adjustment" }] }), context);
        check(headerAllowance.Complete && (string?)headerAdjustment?.Element("Amount") == "1" &&
            (string?)headerAdjustment?.Element("TaxCategoryCode") == "E" && !headerReason.Complete &&
            headerReason.Issues.Any(i => i.Message.Contains("document adjustment", StringComparison.Ordinal)),
            "Document allowance amount and VAT are retained while an unrepresentable reason remains incomplete");
        var detailedLine = adjustedLine with { Adjustments = [simple with { Reason = "Special adjustment" }] };
        var delivery = new InvoiceDelivery("Delivery site", "123", "0088", new InvoicePostalAddress("Street", null, null, "City", "75001", null, "FR"));
        var losses = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(adjustedInvoice with { Lines = [detailedLine], Delivery = delivery }), context);
        check(!losses.Complete && losses.Document is null && losses.Issues.Any(i => i.Message.Contains("delivery party name", StringComparison.Ordinal)) &&
            losses.Issues.Any(i => i.Message.Contains("location identifier", StringComparison.Ordinal)) &&
            losses.Issues.Any(i => i.Message.Contains("line adjustment", StringComparison.Ordinal)),
            "Unrepresentable delivery and adjustment details produce independent incomplete findings");

        var missingReferenceId = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with
        { ReferencedInvoiceId = null, ReferencedInvoiceDate = new DateOnly(2026, 10, 1) }), context);
        check(!missingReferenceId.Complete && missingReferenceId.Issues.Any(i => i.Message.Contains("header reference", StringComparison.Ordinal)),
            "A dated header reference without the target's required identifier is incomplete");

        var foreign = invoice with
        {
            Seller = invoice.Seller! with { VatId = "DE123456789", CountryCode = "DE", CompanyId = null, CompanyScheme = null },
            Buyer = invoice.Buyer! with { Name = "A😀BC", VatId = null, CountryCode = "US", CompanyId = null, CompanyScheme = null }
        };
        var foreignBytes = InvoiceXml.Write(foreign);
        var selected = FrenchOrdinaryInvoiceReporting15.Create(foreignBytes, context with { SellerIdScheme = "0223", BuyerIdScheme = "0227" });
        var selectedXml = selected.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(selected.Document.Xml));
        var sellerId = selectedXml?.Descendants("Seller").SingleOrDefault()?.Element("CompanyId");
        var buyerId = selectedXml?.Descendants("Buyer").SingleOrDefault()?.Element("CompanyId");
        var unspecified = FrenchOrdinaryInvoiceReporting15.Create(foreignBytes, context);
        check(selected.Complete && (string?)sellerId == "DE123456789" && (string?)sellerId?.Attribute("schemeId") == "0223" &&
            (string?)buyerId == "USA😀BC" && (string?)buyerId?.Attribute("schemeId") == "0227" && !unspecified.Complete,
            "Authenticated foreign qualifiers derive identifiers without inventing missing legal identifiers");
        var conflicts = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with { Delivery = delivery }),
            context with { SellerIdScheme = "0228", BuyerIdScheme = "0229" });
        check(!conflicts.Complete && conflicts.Issues.Count(i => i.Rule == "BR-FR-MAP-16") == 2 &&
            conflicts.Issues.Any(i => i.Message.Contains("delivery party name", StringComparison.Ordinal)),
            "Independent seller, buyer and delivery mapping problems remain visible together");
    }
}
