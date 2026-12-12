// Checks transmission uniqueness against caller-supplied prior records.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One previously recorded transmission's G8.05 identity.</summary>
public sealed record FrenchReportingTransmissionIdentity(string TransmissionId, string PlatformId, string DeclarantSiren,
    DateOnly PeriodStart, DateOnly PeriodEnd);

/// <summary>Caller-authenticated complete prior history, bound to the exact report being checked.</summary>
public sealed record FrenchReportingTransmissionHistory(string InputSha256, IReadOnlyCollection<FrenchReportingTransmissionIdentity> PriorTransmissions);

public static class FrenchReporting15TransmissionUniqueness
{
    /// <summary>Checks G8.05 of the supplied 1.5 material against an independently supplied complete history.</summary>
    public static FrenchReporting15Result Check(byte[] xml, FrenchReportingTransmissionHistory? history)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            if (history?.PriorTransmissions is null || history.PriorTransmissions.Count > 10000 ||
                !string.Equals(history.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            XElement One(XElement parent, string name)
            {
                var elements = parent.Elements(name).Take(2).ToArray();
                return elements.Length == 1 ? elements[0] : throw new InvalidDataException();
            }
            string Text(XElement element, bool allowScheme = false)
            {
                if (element.HasElements || string.IsNullOrWhiteSpace(element.Value) ||
                    element.Attributes().Any(a => !a.IsNamespaceDeclaration && !(allowScheme && a.Name == XName.Get("schemeId"))))
                    throw new InvalidDataException();
                return element.Value;
            }
            var document = One(root, "ReportDocument");
            var transmissionId = Text(One(document, "Id"));
            var platform = One(One(document, "Sender"), "Id");
            var declarant = One(One(document, "Issuer"), "Id");
            var platformId = Text(platform, allowScheme: true);
            var siren = Text(declarant, allowScheme: true);
            if ((string?)platform.Attribute("schemeId") != "0238" || platformId.Length != 4 || platformId.Any(c => c is < '0' or > '9') ||
                (string?)declarant.Attribute("schemeId") != "0002" || siren.Length != 9 || siren.Any(c => c is < '0' or > '9'))
                throw new InvalidDataException();
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var period = One(reports[0], "ReportPeriod");
            if (!DateOnly.TryParseExact(Text(One(period, "StartDate")), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !DateOnly.TryParseExact(Text(One(period, "EndDate")), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
                start.Year is < 2000 or > 2099 || end.Year is < 2000 or > 2099 || end <= start)
                throw new InvalidDataException();
            var identity = new FrenchReportingTransmissionIdentity(transmissionId, platformId, siren, start, end);
            var complete = true;
            var duplicate = false;
            foreach (var prior in history.PriorTransmissions)
            {
                if (prior is null || string.IsNullOrWhiteSpace(prior.TransmissionId) || prior.PlatformId is null || prior.PlatformId.Length != 4 ||
                    prior.PlatformId.Any(c => c is < '0' or > '9') || prior.DeclarantSiren is null || prior.DeclarantSiren.Length != 9 ||
                    prior.DeclarantSiren.Any(c => c is < '0' or > '9') || prior.PeriodStart.Year is < 2000 or > 2099 ||
                    prior.PeriodEnd.Year is < 2000 or > 2099 || prior.PeriodEnd <= prior.PeriodStart)
                {
                    complete = false;
                    continue;
                }
                if (prior == identity) duplicate = true;
            }
            var issues = new List<Issue>();
            if (duplicate)
                issues.Add(new Issue("france-reporting-1.5", "error", "This transmission identifier has already been recorded for the same platform, declarant and period.", "FR-PPF-G8-05"));
            if (!complete)
                issues.Add(new Issue("france-reporting-1.5", "information", "Some prior transmission records could not be assessed.", "FR-PPF-G8-05"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.5", "information", "Transmission uniqueness requires unambiguous report fields and matching complete prior history.", "FR-PPF-G8-05")]);
        }
    }
}
