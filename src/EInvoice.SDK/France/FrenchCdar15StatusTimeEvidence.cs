// Reconciles status-timestamp time-basis evidence without choosing between conflicting specifications.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated time-basis facts for the exact CDAR message and status timestamp.</summary>
public sealed record FrenchCdarStatusTime15Evidence(string InputSha256, string StatusTimestamp,
    bool? IsPublicPlatformExchange, bool? UsesCet, bool? UsesParisTime);

/// <summary>Checks CDV-18 while preserving the CET and Paris-time ambiguity for platform exchanges.</summary>
public static class FrenchCdar15StatusTimeEvidence
{
    /// <remarks>The caller authenticates the exchange and time-basis facts; the digest binds them to the captured message only.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, FrenchCdarStatusTime15Evidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var root = FrenchBoundedXml.Load(snapshot);
            XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            if (root.Name != rsm + "CrossDomainAcknowledgementAndResponse") throw new InvalidDataException();
            var acknowledgements = root.Elements(rsm + "AcknowledgementDocument").Take(2).ToArray();
            var groups = acknowledgements.Elements(ram + "IssueDateTime").Take(2).ToArray();
            var values = groups.Elements(udt + "DateTimeString").Take(2).ToArray();
            if (acknowledgements.Length != 1 || groups.Length != 1 || values.Length != 1 || values[0].HasElements ||
                (string?)values[0].Attribute("format") != "204" || values[0].Value.Length != 14 ||
                !values[0].Value.All(char.IsAsciiDigit) ||
                !DateTime.TryParseExact(values[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return Incomplete();
            if (evidence is null || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) ||
                evidence.StatusTimestamp != values[0].Value || evidence.IsPublicPlatformExchange is null) return Incomplete();
            var exchanged = root.Elements(rsm + "ExchangedDocument").Take(2).ToArray();
            if (exchanged.Length > 1) return Incomplete();
            var parties = exchanged.Elements().Where(p => p.Name == ram + "SenderTradeParty" || p.Name == ram + "RecipientTradeParty");
            var identifiedPlatform = parties.Any(p =>
            {
                var roles = p.Elements(ram + "RoleCode").Take(2).ToArray();
                return roles.Length == 1 && !roles[0].HasElements && roles[0].Value == "DFH" &&
                    p.Elements(ram + "GlobalID").Any(id => !id.HasElements && (string?)id.Attribute("schemeID") == "0238" && id.Value == "0000");
            });
            if (evidence.IsPublicPlatformExchange == false && identifiedPlatform) return Incomplete();
            if (evidence.IsPublicPlatformExchange == false)
                return evidence.UsesCet switch { true => new(true, []), false => Violation(), _ => Incomplete() };
            if (evidence.UsesCet == true && evidence.UsesParisTime == true) return new(true, []);
            if (evidence.UsesCet == false && evidence.UsesParisTime == false) return Violation();
            return Incomplete();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchCdar15SupplementResult Incomplete() => new(false,
        [new Issue("france-cdar-1.5", "information", "The status time basis or the applicable interpretation is uncertain or not bound to this message.", "BR-FR-CDV-18")]);

    private static FrenchCdar15SupplementResult Violation() => new(true,
        [new Issue("france-cdar-1.5", "error", "The authenticated status time basis fails the applicable interpretations.", "BR-FR-CDV-18")]);
}
