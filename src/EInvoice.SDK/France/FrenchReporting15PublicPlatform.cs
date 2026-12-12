// Checks transmission restrictions for a caller-authenticated PPF exchange.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated indication that this exact transmission is sent to the public platform.</summary>
public sealed record FrenchReportingPublicPlatformEvidence(string InputSha256, bool SentToPublicPlatform);

/// <summary>Checks selected PPF transmission rules from the supplied 1.5 material.</summary>
public static class FrenchReporting15PublicPlatform
{
    public static FrenchReporting15Result Check(byte[] xml, FrenchReportingPublicPlatformEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            if (evidence is null || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            if (!evidence.SentToPublicPlatform) return new(true, []);
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            if (documents.Length != 1) throw new InvalidDataException();
            var document = documents[0];
            var senders = document.Elements("Sender").Take(2).ToArray();
            if (senders.Length > 1) complete = false;
            else if (senders.Length == 0)
            {
                issues.Add(new Issue("france-reporting-1.5", "error", "A public-platform transmission requires a platform sender identifier.", "FR-PPF-G6-22"));
                issues.Add(new Issue("france-reporting-1.5", "error", "A public-platform transmission requires sender role WK.", "FR-PPF-G7-51"));
            }
            else
            {
                var ids = senders[0].Elements("Id").Take(2).ToArray();
                if (ids.Length > 1 || ids.Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeId"))) complete = false;
                else if (ids.Length == 0 || (string?)ids[0].Attribute("schemeId") != "0238" || ids[0].Value.Length != 4)
                    issues.Add(new Issue("france-reporting-1.5", "error", "A public-platform sender requires a four-character platform identifier with scheme 0238.", "FR-PPF-G6-22"));
                var roles = senders[0].Elements("RoleCode").Take(2).ToArray();
                if (roles.Length > 1 || roles.Any(x => x.HasElements)) complete = false;
                else if (roles.Length == 0 || roles[0].Value != "WK")
                    issues.Add(new Issue("france-reporting-1.5", "error", "A public-platform transmission requires sender role WK.", "FR-PPF-G7-51"));
            }
            var types = document.Elements("TypeCode").Take(2).ToArray();
            if (types.Length > 1 || types.Any(x => x.HasElements)) complete = false;
            else if (types.Length == 0 || types[0].Value is not ("IN" or "RE"))
                issues.Add(new Issue("france-reporting-1.5", "error", "A public-platform transmission type must be IN or RE.", "FR-PPF-G8-01"));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Public-platform transmission rules require matching exchange evidence and unambiguous fields."));
        return new(complete, issues.AsReadOnly());
    }
}
