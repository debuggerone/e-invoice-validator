using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks authenticated Paris time-basis evidence for mapped public-platform timestamps.</summary>
public static class FrenchCdar15TimestampContext
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    /// <remarks>Keys are message, status, reference:N:receipt and reference:N:detail:M, using one-based positions. The caller authenticates and binds the evidence to the exact input.</remarks>
    public static FrenchCdar15SupplementResult Check(byte[] xml, bool addressedToPublicPlatform, IReadOnlyDictionary<string, bool>? evidence)
        => CheckCore(xml, addressedToPublicPlatform, evidence, false);

    // Keep status syntax and all other timestamp checks; the status time basis is reconciled separately.
    internal static FrenchCdar15SupplementResult CheckWithoutStatusBasis(byte[] xml, bool publicExchange, IReadOnlyDictionary<string, bool>? evidence)
        => CheckCore(xml, publicExchange, evidence, true);

    private static FrenchCdar15SupplementResult CheckCore(byte[] xml, bool addressedToPublicPlatform, IReadOnlyDictionary<string, bool>? evidence, bool skipStatusBasis)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (!addressedToPublicPlatform) return new(true, []);
        try
        {
            if (evidence?.Count > 10_000) return new(false, [new Issue("france-cdar-1.5", "information", "Too many timestamp evidence entries.")]);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse")
                return new(false, [new Issue("france-cdar-1.5", "information", "The document is not a CDAR message.")]);
            var exchanged = root.Elements(Rsm + "ExchangedDocument").Take(2).ToArray();
            var acknowledgements = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (exchanged.Length != 1 || acknowledgements.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The message or acknowledgement group is missing or ambiguous.")]);
            var issues = new List<Issue>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            var complete = true;
            void CheckGroup(IEnumerable<XElement> groups, string key, bool required)
            {
                var selected = groups.Take(2).ToArray();
                if (selected.Length == 0) { if (required) complete = false; return; }
                used.Add(key);
                if (selected.Length != 1) { complete = false; return; }
                var values = selected[0].Elements(Udt + "DateTimeString").Take(2).ToArray();
                if (values.Length > 1 || values.Any(v => v.HasElements)) { complete = false; return; }
                if (values.Length == 0 || (string?)values[0].Attribute("format") != "204" ||
                    values[0].Value.Length != 14 || !DateTime.TryParseExact(values[0].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.5", "error", "The public-platform timestamp requires a valid value and format 204: " + key + ".", "FR-PPF-G7-06"));
                    else complete = false;
                    return;
                }
                if (skipStatusBasis && key == "status") return;
                if (evidence is null || !evidence.TryGetValue(key, out var isParis)) { complete = false; return; }
                if (!isParis)
                {
                    if (issues.Count < 999) issues.Add(new Issue("france-cdar-1.5", "error", "The supplied timestamp evidence is not Paris local time: " + key + ".", "FR-PPF-G7-06"));
                    else complete = false;
                }
            }
            CheckGroup(exchanged[0].Elements(Ram + "IssueDateTime"), "message", true);
            CheckGroup(acknowledgements[0].Elements(Ram + "IssueDateTime"), "status", true);
            var references = acknowledgements[0].Elements(Ram + "ReferenceReferencedDocument").ToArray();
            for (var i = 0; i < references.Length; i++)
            {
                var prefix = "reference:" + (i + 1).ToString(CultureInfo.InvariantCulture);
                CheckGroup(references[i].Elements(Ram + "ReceiptDateTime"), prefix + ":receipt", false);
                var details = references[i].Elements(Ram + "SpecifiedDocumentStatus").ToArray();
                for (var j = 0; j < details.Length; j++)
                    CheckGroup(details[j].Elements(Ram + "ReferenceDateTime"), prefix + ":detail:" + (j + 1).ToString(CultureInfo.InvariantCulture), false);
            }
            if (evidence is not null && evidence.Keys.Any(key => !used.Contains(key))) complete = false;
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "Paris time-basis evidence or its timestamp is missing or ambiguous.", "FR-PPF-G7-06"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The public-platform timestamp context could not be checked.")]);
        }
    }
}
