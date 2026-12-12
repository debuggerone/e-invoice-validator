// Checks the 1.4 transmission uniqueness key against caller-authenticated history.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One previously transmitted 1.4 declaration identity; platform is not part of this edition's key.</summary>
public sealed record FrenchReporting14TransmissionIdentity(string TransmissionId, string DeclarantSiren, DateOnly PeriodStart, DateOnly PeriodEnd);
/// <summary>Complete caller-authenticated transmission history bound to exact report bytes.</summary>
public sealed record FrenchReporting14TransmissionHistory(string InputSha256, IReadOnlyCollection<FrenchReporting14TransmissionIdentity> PriorTransmissions);

internal static class FrenchReporting14TransmissionHistoryCheck
{
    internal static FrenchReporting15Result Check(byte[] xml, string hash, XmlInputLimits limits, FrenchReporting14TransmissionHistory? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (evidence?.PriorTransmissions is null || evidence.PriorTransmissions.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            XElement One(XElement parent, string name)
            {
                var elements = parent.Elements(name).Take(2).ToArray();
                return elements.Length == 1 ? elements[0] : throw new InvalidDataException();
            }
            string Text(XElement value, bool scheme = false)
            {
                if (value.HasElements || string.IsNullOrWhiteSpace(value.Value) ||
                    value.Attributes().Any(a => !a.IsNamespaceDeclaration && !(scheme && a.Name == XName.Get("schemeId")))) throw new InvalidDataException();
                return value.Value;
            }
            var document = One(root, "ReportDocument");
            var id = Text(One(document, "Id"));
            var issuer = One(One(document, "Issuer"), "Id");
            var siren = Text(issuer, true);
            if ((string?)issuer.Attribute("schemeId") != "0002" || siren.Length != 9 || siren.Any(c => c is < '0' or > '9')) throw new InvalidDataException();
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var period = One(reports[0], "ReportPeriod");
            if (!DateOnly.TryParseExact(Text(One(period, "StartDate")), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !DateOnly.TryParseExact(Text(One(period, "EndDate")), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
                start.Year is < 2000 or > 2099 || end.Year is < 2000 or > 2099 || end <= start) throw new InvalidDataException();
            var key = new FrenchReporting14TransmissionIdentity(id, siren, start, end);
            var duplicate = false;
            foreach (var item in evidence.PriorTransmissions)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.TransmissionId) || item.DeclarantSiren is not { Length: 9 } ||
                    item.DeclarantSiren.Any(c => c is < '0' or > '9') || item.PeriodStart.Year is < 2000 or > 2099 ||
                    item.PeriodEnd.Year is < 2000 or > 2099 || item.PeriodEnd <= item.PeriodStart) { complete = false; continue; }
                if (item == key) duplicate = true;
            }
            if (duplicate) issues.Add(new Issue("france-reporting-1.4", "error", "This transmission identifier is already recorded for the declarant and period.", "FR-PPF-G8-05"));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Complete, report-bound transmission history and unambiguous fields are required.", "FR-PPF-G8-05"));
        return new(complete, issues.AsReadOnly());
    }
}
