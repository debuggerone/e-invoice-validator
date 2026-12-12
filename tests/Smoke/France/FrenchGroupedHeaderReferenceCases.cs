using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchGroupedHeaderReferenceCases
{
    internal static void Run(Action<bool, string> check, byte[] ublSource, FrenchReportingView15 first,
        FrenchReportingView15 second, FrenchGroupedInvoiceReporting15Context baseContext)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
        var ubl = XDocument.Parse(Encoding.UTF8.GetString(ublSource));
        var firstLine = ubl.Root!.Element(cac + "InvoiceLine")!;
        foreach (var id in new[] { "OLD-1", "OLD-2" })
            firstLine.AddBeforeSelf(new XElement(cac + "BillingReference", new XElement(cac + "InvoiceDocumentReference",
                new XElement(cbc + "ID", id), new XElement(cbc + "IssueDate", "2026-10-01+02:00"))));
        var cii = new XDocument(new XElement(rsm + "CrossIndustryInvoice",
            new XElement(rsm + "ExchangedDocumentContext", new XElement(ram + "BusinessProcessSpecifiedDocumentContextParameter", new XElement(ram + "ID", "S8"))),
            new XElement(rsm + "SupplyChainTradeTransaction", new XElement(ram + "ApplicableHeaderTradeSettlement",
                new XElement(ram + "InvoiceReferencedDocument", new XElement(ram + "IssuerAssignedID", "OLD-1"),
                    new XElement(ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString", new XAttribute("format", "102"), "20261001"))),
                new XElement(ram + "InvoiceReferencedDocument", new XElement(ram + "IssuerAssignedID", "OLD-2"),
                    new XElement(ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString", new XAttribute("format", "102"), "20261001")))))));
        foreach (var document in new[] { ubl, cii })
        {
            var bytes = Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var views = new[]
            {
                first with { SourceSha256 = hash, PreviousInvoiceId = "GROUP-1", PreviousInvoiceDate = new DateOnly(2026, 9, 1), AdditionalPreviousInvoiceReferences = [] },
                second with { SourceSha256 = hash, PreviousInvoiceId = "GROUP-2", PreviousInvoiceDate = new DateOnly(2026, 9, 2), AdditionalPreviousInvoiceReferences = [] }
            };
            var facts = new FrenchGroupedHeaderReferenceContext15(hash, new Dictionary<string, bool>
            { [first.InvoiceId] = true, [second.InvoiceId] = false });
            var context = baseContext with { SourceSha256 = hash, HeaderReferences = facts };
            var output = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context);
            var invoice1 = output.Documents.Count == 2 ? XDocument.Parse(Encoding.UTF8.GetString(output.Documents[0].Document.Xml)).Descendants("Invoice").Single() : null;
            var invoice2 = output.Documents.Count == 2 ? XDocument.Parse(Encoding.UTF8.GetString(output.Documents[1].Document.Xml)).Descendants("Invoice").Single() : null;
            var references1 = invoice1?.Elements("ReferencedDocument").ToArray() ?? [];
            var references2 = invoice2?.Elements("ReferencedDocument").ToArray() ?? [];
            var missing = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with { HeaderReferences = null });
            var stale = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with { HeaderReferences = facts with { InputSha256 = new string('0', 64) } });
            var partial = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with
            { HeaderReferences = facts with { ByInvoice = new Dictionary<string, bool> { [first.InvoiceId] = true } } });
            check(output.Complete && references1.Select(reference => (string?)reference.Element("ID")).SequenceEqual(new[] { "GROUP-1", "OLD-1", "OLD-2" }) &&
                (string?)references1[1].Element("IssueDate") == "20261001" && references2.Length == 1 && (string?)references2[0].Element("ID") == "GROUP-2" &&
                !missing.Complete && missing.Documents.Count == 0 && !stale.Complete && stale.Documents.Count == 0 && !partial.Complete && partial.Documents.Count == 0,
                "Grouped reporting allocates all applicable header references without replacing group references");
            var perReference = new FrenchGroupedHeaderReferenceContext15(hash, new Dictionary<string, bool>())
            {
                HeaderReferenceOccurrencesByInvoice = new Dictionary<string, IReadOnlyDictionary<int, bool>>
                {
                    [first.InvoiceId] = new Dictionary<int, bool> { [0] = true, [1] = false },
                    [second.InvoiceId] = new Dictionary<int, bool> { [0] = false, [1] = true }
                }
            };
            var detailed = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with { HeaderReferences = perReference });
            var detailedFirst = detailed.Documents.Count == 2 ? XDocument.Parse(Encoding.UTF8.GetString(detailed.Documents[0].Document.Xml)).Descendants("Invoice").Single() : null;
            var detailedSecond = detailed.Documents.Count == 2 ? XDocument.Parse(Encoding.UTF8.GetString(detailed.Documents[1].Document.Xml)).Descendants("Invoice").Single() : null;
            var incompleteFacts = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with
            {
                HeaderReferences = perReference with { HeaderReferenceOccurrencesByInvoice = new Dictionary<string, IReadOnlyDictionary<int, bool>>
                { [first.InvoiceId] = new Dictionary<int, bool> { [0] = true }, [second.InvoiceId] = new Dictionary<int, bool> { [0] = false, [1] = true } } }
            });
            var conflictingFacts = FrenchGroupedInvoiceReporting15.CreateFromViews(bytes, views, context with
            { HeaderReferences = perReference with { ByInvoice = new Dictionary<string, bool> { [first.InvoiceId] = true } } });
            check(detailed.Complete && detailedFirst!.Elements("ReferencedDocument").Select(reference => (string?)reference.Element("ID")).SequenceEqual(new[] { "GROUP-1", "OLD-1" }) &&
                detailedSecond!.Elements("ReferencedDocument").Select(reference => (string?)reference.Element("ID")).SequenceEqual(new[] { "GROUP-2", "OLD-2" }) &&
                !incompleteFacts.Complete && incompleteFacts.Documents.Count == 0 && !conflictingFacts.Complete && conflictingFacts.Documents.Count == 0,
                "Each grouped reporting invoice retains only its individually allocated header references");
            var unsupported = new XDocument(document);
            var reference = unsupported.Descendants(cii == document ? ram + "InvoiceReferencedDocument" : cac + "InvoiceDocumentReference").First();
            reference.Add(new XElement(cii == document ? ram + "TypeCode" : cbc + "DocumentTypeCode", "380"));
            var unsupportedBytes = Encoding.UTF8.GetBytes(unsupported.ToString(SaveOptions.DisableFormatting));
            var unsupportedHash = Convert.ToHexString(SHA256.HashData(unsupportedBytes));
            var unsupportedViews = views.Select(view => view with { SourceSha256 = unsupportedHash }).ToArray();
            var bad = FrenchGroupedInvoiceReporting15.CreateFromViews(unsupportedBytes, unsupportedViews,
                context with { SourceSha256 = unsupportedHash, HeaderReferences = facts with { InputSha256 = unsupportedHash } });
            check(!bad.Complete && bad.Documents.Count == 0, "Unsupported source header reference fields remain incomplete");
        }
    }
}
