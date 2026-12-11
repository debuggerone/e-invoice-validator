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
