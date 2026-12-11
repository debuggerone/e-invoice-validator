using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchOrdinaryReportingCases
{
    internal static void Run(Action<bool, string> check, FrenchReporting15Envelope envelope)
    {
        var seller = new InvoiceParty("Seller", VatId: "FR123", CountryCode: "FR", CompanyId: "123456789", CompanyScheme: "0002");
        var buyer = new InvoiceParty("Buyer", VatId: "FR987", CountryCode: "FR", CompanyId: "987654321", CompanyScheme: "0002");
        var context = new FrenchOrdinaryInvoiceReporting15Context(envelope, VatExemptionDescriptions: new Dictionary<string, string> { ["VATEX-TEST"] = "Verified exemption" });
        foreach (var syntax in new[] { InvoiceSyntax.UblInvoice, InvoiceSyntax.CrossIndustryInvoice })
        {
            var invoice = new InvoiceDocument
            {
                Syntax = syntax, Id = "INV-1", IssueDate = new DateOnly(2026, 12, 5), ProcessId = "S1", TypeCode = "380", CurrencyCode = "EUR",
                Seller = seller, Buyer = buyer, Note = "#AAB#Legal note", NoteSubjectCode = "AAB",
                Lines = [new InvoiceLine("1", "Consulting", 1m, "C62", 100m, 100m, "E", 0m, "VAT")],
                TaxSubtotals = [new InvoiceTaxSubtotal("E", 0m, 100m, 0m, "VAT", "VATEX-TEST")],
                Totals = new InvoiceTotals(100m, 100m, 0m, 100m, null, null, null, null, 100m)
            };
            var bytes = InvoiceXml.Write(invoice);
            var output = FrenchOrdinaryInvoiceReporting15.Create(bytes, context);
            var report = output.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(output.Document.Xml));
            check(output.Complete && output.Document is { FullCoverageEstablished: false } &&
                (string?)report?.Descendants("TaxExemptionReason").SingleOrDefault() == "Verified exemption" &&
                (string?)report?.Descendants("IncludedNote").SingleOrDefault()?.Element("Content") == "Legal note" &&
                (string?)report?.Descendants("Line").SingleOrDefault()?.Element("Price")?.Element("AllowanceChargeBaseAmount") == "100",
                "Ordinary UBL and CII invoices map source VATEX, notes and gross fallback into 10.1");
            var withDelivery = invoice with
            {
                TaxRepresentative = new InvoiceTaxRepresentative("Representative", "FRREP", null),
                Delivery = new InvoiceDelivery(null, null, null, new InvoicePostalAddress("Street", "Second", "Third", "Paris", "75001", null, "FR"))
            };
            var mappedDelivery = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(withDelivery), context);
            var deliveryXml = mappedDelivery.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(mappedDelivery.Document.Xml));
            var representative = deliveryXml?.Descendants("SellerTaxRepresentative").SingleOrDefault()?.Element("TaxRegistrationId");
            check(mappedDelivery.Complete && (string?)representative == "FRREP" &&
                (string?)representative?.Attribute("schemeId") == (syntax == InvoiceSyntax.CrossIndustryInvoice ? "VA" : "VAT") &&
                (string?)deliveryXml?.Descendants("Delivery").SingleOrDefault()?.Element("Location")?.Element("LineThree") == "Third",
                "Tax representative scheme and third delivery address line are preserved");
            if (syntax == InvoiceSyntax.CrossIndustryInvoice)
            {
                var priceLine = new InvoiceLine("1", "Consulting", 2m, "C62", 50m, 100m, "E", 0m, "VAT", PriceBaseQuantity: 1m, PriceBaseUnitCode: "C62")
                { GrossUnitPrice = 120m, PriceDiscountAmount = 20m, HasSeparateGrossPriceBase = true, GrossPriceBaseQuantity = 2m, GrossPriceBaseUnitCode = "C62" };
                var priced = FrenchOrdinaryInvoiceReporting15.Create(InvoiceXml.Write(invoice with { Lines = [priceLine] }), context);
                var price = priced.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(priced.Document.Xml)).Descendants("Price").SingleOrDefault();
                check(priced.Complete && (string?)price?.Element("PriceAmount") == "50" &&
                    (string?)price?.Element("AllowanceChargeBaseAmount") == "60" && (string?)price?.Element("AllowanceChargeAmount") == "10",
                    "Separate gross and net price bases are converted to unit prices without precision loss");
                XNamespace r = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace a = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                var extended = invoice with { CustomizationId = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended" };
                var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(extended)));
                var lineDelivery = source.Root!.Element(r + "SupplyChainTradeTransaction")!.Element(a + "IncludedSupplyChainTradeLineItem")!.Element(a + "SpecifiedLineTradeDelivery")!;
                lineDelivery.Add(new XElement(a + "ShipToTradeParty", new XElement(a + "Name", "Site"),
                    new XElement(a + "GlobalID", new XAttribute("schemeID", "0088"), "123"),
                    new XElement(a + "PostalTradeAddress", new XElement(a + "CountryID", "FR"))));
                var sourceBytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
                var extendedResult = FrenchOrdinaryInvoiceReporting15.Create(sourceBytes, context);
                var extendedReport = extendedResult.Document is null ? null : XDocument.Parse(Encoding.UTF8.GetString(extendedResult.Document.Xml));
                check(extendedResult.Complete && (string?)extendedReport?.Descendants("Line").SingleOrDefault()?.Element("Delivery")?.Element("Location")?.Element("LineOne") == "-" &&
                    !extendedReport!.Descendants("Delivery").Elements("ID").Any(), "Known CII line delivery extension is mapped with placeholders and without the global location ID");
                lineDelivery.Element(a + "ShipToTradeParty")!.Add(new XElement(a + "UnmappedField", "keep"));
                var unknownResult = FrenchOrdinaryInvoiceReporting15.Create(Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting)), context);
                check(!unknownResult.Complete && unknownResult.Document is null, "Unknown line-delivery extension data remains incomplete");
            }
            var withoutDescriptions = FrenchOrdinaryInvoiceReporting15.Create(bytes, context with { VatExemptionDescriptions = null });
            var withoutContext = FrenchOrdinaryInvoiceReporting15.Create(bytes, null);
            check(!withoutDescriptions.Complete && withoutDescriptions.Document is null && !withoutContext.Complete,
                "Ordinary reporting stays incomplete without authenticated VATEX descriptions or envelope context");
            var ambiguous = InvoiceXml.Write(invoice with { Seller = seller with { CompanyScheme = null } });
            var missingScheme = FrenchOrdinaryInvoiceReporting15.Create(ambiguous, context);
            var suppliedScheme = FrenchOrdinaryInvoiceReporting15.Create(ambiguous, context with { SellerIdScheme = "0002" });
            check(!missingScheme.Complete && suppliedScheme.Complete,
                "Ordinary reporting requires the exact source legal identifier scheme when omitted");
        }
    }
}
