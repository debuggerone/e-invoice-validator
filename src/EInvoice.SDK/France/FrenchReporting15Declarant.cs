// Checks the French reporting declarant using report-bound INSEE evidence.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated INSEE evidence for the declarant in the exact report.</summary>
public sealed record FrenchReportingDeclarantEvidence(string InputSha256, string Siren, bool KnownToInsee);

/// <summary>Checks the dated flow 10 declarant requirement.</summary>
public static class FrenchReporting15Declarant
{
    public static FrenchReporting15Result Check(byte[] xml, DateOnly controlDate, FrenchReportingDeclarantEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (controlDate < new DateOnly(2026, 9, 1)) return new(true, []);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            if (documents.Length > 1) throw new InvalidDataException();
            var issuers = documents.Elements("Issuer").Take(2).ToArray();
            if (issuers.Length > 1) throw new InvalidDataException();
            var identifiers = issuers.Elements("Id").Take(2).ToArray();
            if (identifiers.Length > 1 || identifiers.Any(i => i.HasElements || i.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeId")))
                throw new InvalidDataException();
            if (identifiers.Length == 0 || (string?)identifiers[0].Attribute("schemeId") != "0002" ||
                identifiers[0].Value.Length != 9 || identifiers[0].Value.Any(c => c is < '0' or > '9'))
                return new(true, [new Issue("france-reporting-1.5", "error", "The declarant requires a nine-digit SIREN with scheme 0002.", "FR-PPF-G6-26")]);
            var digest = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is null || !string.Equals(evidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase) || evidence.Siren != identifiers[0].Value)
                return new(false, [new Issue("france-reporting-1.5", "information", "Authenticated INSEE evidence for the exact report and declarant is unavailable.", "FR-PPF-G6-26")]);
            return evidence.KnownToInsee ? new(true, []) :
                new(true, [new Issue("france-reporting-1.5", "error", "The declarant SIREN is not known to INSEE according to the supplied evidence.", "FR-PPF-G6-26")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.5", "information", "The declarant could not be checked unambiguously.", "FR-PPF-G6-26")]);
        }
    }
}
