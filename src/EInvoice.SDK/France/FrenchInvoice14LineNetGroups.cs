using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 extended GROUP-line net amount reconciliation.</summary>
public static class FrenchInvoice14LineNetGroups
{
    private sealed record Line(string Id, string? Parent, string? Status, decimal? Amount, bool HasAmount);

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            var profile = profiles[0].Value;
            if (profile == en || (isCii && profile == basicWl)) return new(true, []);
            if (profile != ctc && !(isCii && profile == fx)) return Incomplete();
            XElement[] rawLines;
            string? invoiceId = null;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                rawLines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else
            {
                var ids = root.Elements(cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) return Incomplete();
                invoiceId = ids[0].Value;
                rawLines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            }
            if (rawLines.Length > 10000) return Incomplete();
            var lines = new List<Line>();
            var knownIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in rawLines)
            {
                var document = isCii ? raw.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [raw];
                if (document.Length != 1) return Incomplete();
                var ids = document.Elements(isCii ? ram + "LineID" : cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !knownIds.Add(ids[0].Value)) return Incomplete();
                XElement[] statuses, parents;
                if (isCii)
                {
                    statuses = document.Elements(ram + "LineStatusReasonCode").Take(2).ToArray();
                    parents = document.Elements(ram + "ParentLineID").Take(2).ToArray();
                }
                else
                {
                    var refs = raw.Elements(cac + "BillingReference").Take(10001).ToArray();
                    if (refs.Length > 10000) return Incomplete();
                    var matching = new List<XElement>();
                    foreach (var reference in refs)
                    {
                        var refIds = reference.Elements(cac + "InvoiceDocumentReference").Elements(cbc + "ID").Take(2).ToArray();
                        if (refIds.Length > 1 || refIds.Any(id => id.HasElements)) return Incomplete();
                        if (refIds.Length == 1 && refIds[0].Value == invoiceId) matching.Add(reference);
                    }
                    if (matching.Count > 1) return Incomplete();
                    statuses = matching.SelectMany(r => r.Elements(cac + "InvoiceDocumentReference").Elements(cbc + "DocumentStatusCode")).Take(2).ToArray();
                    parents = matching.SelectMany(r => r.Elements(cac + "BillingReferenceLine").Elements(cbc + "ID")).Take(2).ToArray();
                }
                if (statuses.Length > 1 || parents.Length > 1 || statuses.Concat(parents).Any(e => e.HasElements)) return Incomplete();
                var values = (isCii ? raw.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Elements(ram + "LineTotalAmount") : raw.Elements(cbc + "LineExtensionAmount")).Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) return Incomplete();
                decimal? amount = null;
                if (values.Length == 1)
                {
                    var value = values[0].Value.Trim(' ', '\t', '\r', '\n');
                    var dot = value.IndexOf('.');
                    // BR-DEC-23 limits valid line amounts to two fraction digits;
                    // do not round malformed or higher-precision source values.
                    if ((dot >= 0 && value.Length - dot - 1 > 2) || !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)) return Incomplete();
                    var number = FrenchReportingExactDecimal.Parse(value);
                    amount = number;
                }
                lines.Add(new(ids[0].Value, parents.SingleOrDefault()?.Value, statuses.SingleOrDefault()?.Value, amount, values.Length == 1));
            }
            var issues = new List<Issue>();
            var complete = true;
            var rawChildren = lines.Where(line => line.Parent is not null).ToLookup(line => line.Parent!, StringComparer.Ordinal);
            var normalizedChildren = lines.Where(line => line.Parent is not null).ToLookup(line => line.Parent!.Trim(' ', '\t', '\r', '\n'), StringComparer.Ordinal);
            foreach (var group in lines.Where(line => line.Status == "GROUP" && line.HasAmount))
            {
                // FX EXTENDED normalizes IDs only in BR-FXEXT-08; the child
                // GROUP-presence rule compares the raw ID in all profiles.
                var comparisonId = profile == fx ? group.Id.Trim(' ', '\t', '\r', '\n') : group.Id;
                var candidates = profile == fx ? normalizedChildren[comparisonId] : rawChildren[comparisonId];
                var children = candidates.Where(line => line.Status is "GROUP" or "DETAIL").ToArray();
                var rawGroups = rawChildren[group.Id].Where(line => line.Status == "GROUP").ToArray();
                if (rawGroups.Any(child => !child.HasAmount)) Add(profile == fx ? "BR-FXEXT-12" : "BR-FREXT-12", "A child GROUP line requires its net amount.");
                // Factur-X uses number() on each child, so a missing child
                // amount cannot be silently treated as a numeric zero.
                if (profile == fx && children.Any(child => !child.HasAmount)) { complete = false; continue; }
                // The published XPath sums untyped values as floating point.
                // Reconcile exactly only when a conservative error bound cannot
                // change the rounded cent; larger cases remain incomplete.
                var present = children.Where(child => child.HasAmount).ToArray();
                var maxMagnitude = present.Length == 0 ? 0d : present.Max(child => (double)Math.Abs(child.Amount!.Value));
                var roundingBound = (double)present.Length * present.Length * maxMagnitude * 2.2204460492503131e-16;
                if (Math.Abs(group.Amount!.Value) > 1_000_000_000_000m || roundingBound >= 0.001d)
                { complete = false; continue; }
                try
                {
                    var sum = children.Where(child => child.HasAmount).Aggregate(0m, (current, child) => checked(current + child.Amount!.Value));
                    if (Math.Abs(sum) > 1_000_000_000_000m) { complete = false; continue; }
                    if (group.Amount != sum) Add(profile == fx ? "BR-FXEXT-08" : "BR-FREXT-08", "A GROUP line net amount must equal the net amounts of its GROUP and DETAIL children.");
                }
                catch (OverflowException) { complete = false; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some GROUP line sums cannot be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "GROUP line net amounts cannot be assessed unambiguously.")]);
}
