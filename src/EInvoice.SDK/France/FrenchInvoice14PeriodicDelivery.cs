using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Authenticated period boundaries for one identified invoice line.</summary>
public sealed record FrenchInvoice14LinePeriodEvidence(string LineId, DateOnly Start, DateOnly End);

internal static class FrenchInvoice14PeriodicDelivery
{
    internal static FrenchBusinessContext15Result? Check(byte[] xml, FrenchBusinessContext15Evidence context, FrenchInvoice14DeliveryEvidence facts)
    {
        var evidence = facts.Dates;
        if (evidence is null || !evidence.AllDeliveriesProvided || evidence.Deliveries is null ||
            evidence.Deliveries.Count is 0 or > 10000 ||
            !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return null;
        if (xml.Length > 4_000_000)
            return facts.LinePeriods is null ? FrenchInvoice14ExternalContext.CheckSingleLinePeriodicDelivery(xml, context, evidence) : null;
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return null;
        XElement[] Lines(XElement document)
        {
            if (!isCii) return document.Elements(document.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine").Take(65).ToArray();
            var transactions = document.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            return transactions.Length == 1 ? transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(65).ToArray() : [];
        }
        var lines = Lines(root);
        if (lines.Length is 0 or > 64) return null;
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < lines.Length; index++)
        {
            var fields = (isCii ? lines[index].Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID") : lines[index].Elements(cbc + "ID")).Take(2).ToArray();
            if (fields.Length != 1 || fields[0].HasElements || string.IsNullOrWhiteSpace(fields[0].Value) || !ids.TryAdd(fields[0].Value, index)) return null;
        }
        var groupedFacts = new Dictionary<string, List<FrenchActualDelivery15>>(StringComparer.Ordinal);
        foreach (var delivery in evidence.Deliveries)
        {
            if (delivery is null || delivery.LineId is null || !ids.ContainsKey(delivery.LineId)) return null;
            if (!groupedFacts.TryGetValue(delivery.LineId, out var group)) groupedFacts.Add(delivery.LineId, group = []);
            group.Add(delivery);
        }
        var periods = new Dictionary<string, FrenchInvoice14LinePeriodEvidence>(StringComparer.Ordinal);
        if (facts.LinePeriods is { } linePeriods)
        {
            if (linePeriods.Count > 64) return null;
            foreach (var period in linePeriods)
                if (period is null || string.IsNullOrWhiteSpace(period.LineId) || !ids.ContainsKey(period.LineId) || period.Start > period.End || !periods.TryAdd(period.LineId, period)) return null;
        }
        var issues = new List<Issue>();
        var complete = true;
        foreach (var pair in groupedFacts)
        {
            // Each projection retains the original header but only its own line;
            // a period can therefore never satisfy another line's delivery.
            var projectedRoot = new XElement(root);
            var projectedLines = Lines(projectedRoot);
            for (var index = 0; index < projectedLines.Length; index++) if (index != ids[pair.Key]) projectedLines[index].Remove();
            var projected = Encoding.UTF8.GetBytes(projectedRoot.ToString(SaveOptions.DisableFormatting));
            var lineEvidence = evidence with
            {
                InputSha256 = Convert.ToHexString(SHA256.HashData(projected)), Deliveries = pair.Value.AsReadOnly(),
                PeriodStart = periods.TryGetValue(pair.Key, out var period) ? period.Start : evidence.PeriodStart,
                PeriodEnd = period is not null ? period.End : evidence.PeriodEnd
            };
            var result = FrenchInvoice14ExternalContext.CheckSingleLinePeriodicDelivery(projected, context, lineEvidence);
            if (result is null) { complete = false; continue; }
            complete &= result.Complete;
            foreach (var issue in result.Issues)
            {
                if (issues.Count < 999) issues.Add(issue);
                else complete = false;
            }
        }
        if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "At least one periodic line delivery or period is incomplete or ambiguous.", "BR-FR-CO-17"));
        return new(complete, issues.AsReadOnly());
    }
}
