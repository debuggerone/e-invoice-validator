// Allocates captured header prior-invoice references to grouped reporting views.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchGroupedReportingHeaderReferences15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    internal sealed record Allocation(XElement[] References, IReadOnlyDictionary<string, IReadOnlyList<int>> SelectedByInvoice);

    internal static Allocation Allocate(XElement root, string hash, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedHeaderReferenceContext15? context)
    {
        if (views.Count is 0 or > 10000 || views.Any(view => view is null || string.IsNullOrWhiteSpace(view.InvoiceId) ||
                !string.Equals(view.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) ||
            views.Select(view => view.InvoiceId).Distinct(StringComparer.Ordinal).Count() != views.Count)
            throw new InvalidDataException("Grouped invoice identities are missing or ambiguous.");
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        XElement[] references;
        if (cii)
        {
            var transactions = root.Elements(Cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            var settlements = transactions.Length == 1 ? transactions[0].Elements(Ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray() : [];
            if (settlements.Length != 1) throw new InvalidDataException("The header reference location is ambiguous.");
            references = settlements[0].Elements(Ram + "InvoiceReferencedDocument").Take(10001).ToArray();
        }
        else references = root.Elements(Cac + "BillingReference").Take(10001).ToArray();
        if (references.Length > 10000) throw new InvalidDataException("Too many source header invoice references.");
        if (context is null)
        {
            if (references.Length != 0) throw new InvalidDataException("Header invoice references require allocation to each group.");
            return new(references, new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal));
        }
        if (!string.Equals(context.InputSha256, hash, StringComparison.OrdinalIgnoreCase) || context.ByInvoice is null || context.ByInvoice.Count > 10000)
            throw new InvalidDataException("Header invoice reference allocation is missing or not bound to the source and groups.");
        var facts = new Dictionary<string, bool>(context.ByInvoice, StringComparer.Ordinal);
        var fine = new Dictionary<string, IReadOnlyDictionary<int, bool>>(StringComparer.Ordinal);
        if (context.HeaderReferenceOccurrencesByInvoice is { } suppliedOccurrences)
        {
            if (suppliedOccurrences.Count > 10000)
                throw new InvalidDataException("Too many header reference allocations.");
            foreach (var entry in suppliedOccurrences)
            {
                if (entry.Value is null || entry.Value.Count > 10000)
                    throw new InvalidDataException("A header reference allocation is missing or exceeds its limit.");
                fine.Add(entry.Key, new Dictionary<int, bool>(entry.Value));
            }
        }
        var invoiceIds = views.Select(view => view.InvoiceId).ToHashSet(StringComparer.Ordinal);
        if (fine.Count > 10000 || facts.Keys.Any(key => !invoiceIds.Contains(key)) || fine.Keys.Any(key => !invoiceIds.Contains(key)) ||
            fine.Any(entry => entry.Value is null || facts.ContainsKey(entry.Key)))
            throw new InvalidDataException("Header invoice reference allocation is missing or not bound to the source and groups.");
        var selected = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
        long inspected = 0;
        long selectedCount = 0;
        foreach (var view in views)
        {
            var hasCoarse = facts.TryGetValue(view.InvoiceId, out var applyAll);
            var hasFine = fine.TryGetValue(view.InvoiceId, out var occurrences);
            if (references.Length != 0 && !hasCoarse && !hasFine)
                throw new InvalidDataException("Each group's header reference occurrences require allocation.");
            if (hasCoarse && applyAll && references.Length == 0)
                throw new InvalidDataException("Header reference allocation refers to absent source references.");
            int[] indexes;
            if (hasFine)
            {
                if (occurrences is null || occurrences.Count != references.Length || (inspected += occurrences.Count) > 100000 ||
                    occurrences.Keys.Any(index => index < 0 || index >= references.Length))
                    throw new InvalidDataException("Header reference occurrence allocation is incomplete or outside the source.");
                indexes = occurrences.Where(entry => entry.Value).Select(entry => entry.Key).OrderBy(index => index).ToArray();
            }
            else indexes = hasCoarse && applyAll ? Enumerable.Range(0, references.Length).ToArray() : [];
            selectedCount += indexes.Length;
            if (selectedCount > 100000) throw new InvalidDataException("The allocated header invoice references exceed the mapping limit.");
            selected.Add(view.InvoiceId, Array.AsReadOnly(indexes));
        }
        return new(references, selected);
    }

    internal static IReadOnlyList<FrenchReportingView15> Apply(XElement root, string hash, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedHeaderReferenceContext15? context)
    {
        if (context?.GroupFieldFactsByInvoice is not null)
            throw new InvalidDataException("Multi-seller unit occurrence decisions cannot be projected directly into flow 10.1.");
        var allocation = Allocate(root, hash, views, context);
        var selectedIndexes = allocation.SelectedByInvoice.Values.SelectMany(indexes => indexes).Distinct().ToArray();
        if (selectedIndexes.Length == 0) return views;
        if (views.Any(view => view.AdditionalPreviousInvoiceReferences is null))
            throw new InvalidDataException("A group's existing invoice references are missing.");
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        var mapped = selectedIndexes.ToDictionary(index => index, index => Read(allocation.References[index], cii));
        return Array.AsReadOnly(views.Select(view =>
        {
            if (!allocation.SelectedByInvoice.TryGetValue(view.InvoiceId, out var indexes) || indexes.Count == 0) return view;
            return view with { AdditionalPreviousInvoiceReferences = Array.AsReadOnly(view.AdditionalPreviousInvoiceReferences.Concat(indexes.Select(index => mapped[index])).ToArray()) };
        }).ToArray());
    }

    private static FrenchReportingPriorInvoice15 Read(XElement reference, bool cii)
    {
        static bool HasAttributes(XElement element) => element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration);
        static bool HasText(XElement element) => element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value));
        if (HasAttributes(reference) || HasText(reference)) throw new InvalidDataException("A header reference has unsupported content.");
        if (!cii)
        {
            var documents = reference.Elements(Cac + "InvoiceDocumentReference").Take(2).ToArray();
            if (documents.Length != 1 || reference.Elements().Any(element => element.Name != Cac + "InvoiceDocumentReference"))
                throw new InvalidDataException("A header billing reference cannot be represented as an invoice reference.");
            reference = documents[0];
            if (HasAttributes(reference) || HasText(reference)) throw new InvalidDataException("A header invoice reference has unsupported content.");
        }
        var idName = cii ? Ram + "IssuerAssignedID" : Cbc + "ID";
        var dateName = cii ? Ram + "FormattedIssueDateTime" : Cbc + "IssueDate";
        if (reference.Elements().Any(element => element.Name != idName && element.Name != dateName))
            throw new InvalidDataException("A header invoice reference has fields unavailable in flow 10.1.");
        var ids = reference.Elements(idName).Take(2).ToArray();
        var dates = reference.Elements(dateName).Take(2).ToArray();
        if (ids.Length > 1 || dates.Length > 1 || ids.Any(id => id.HasElements || HasAttributes(id) || string.IsNullOrWhiteSpace(id.Value)))
            throw new InvalidDataException("A header invoice reference is ambiguous.");
        DateOnly? date = null;
        if (dates.Length == 1)
        {
            var field = dates[0];
            if (cii)
            {
                if (HasAttributes(field) || HasText(field)) throw new InvalidDataException("A header reference date is ambiguous.");
                var children = field.Elements().Take(2).ToArray();
                if (children.Length != 1 || children[0].Name != Qdt + "DateTimeString" ||
                    children[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "format"))
                    throw new InvalidDataException("A header reference date is unsupported.");
                field = children[0];
            }
            else if (HasAttributes(field)) throw new InvalidDataException("A header reference date has unsupported attributes.");
            DateOnly parsed;
            var valid = cii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(field, out parsed) : FrenchInvoice15DateSupplement.TryReadUblDate(field, out parsed);
            if (!valid)
                throw new InvalidDataException("A header invoice reference date is invalid.");
            date = parsed;
        }
        if (ids.Length == 0 && date is null) throw new InvalidDataException("A header invoice reference has no identifier or date.");
        return new(ids.SingleOrDefault()?.Value, date);
    }
}
