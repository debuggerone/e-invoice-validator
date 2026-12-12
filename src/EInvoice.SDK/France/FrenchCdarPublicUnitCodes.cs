using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks supplied public-platform CDAR measurement units against a trusted list.</summary>
public static class FrenchCdarPublicUnitCodes
{
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    public static FrenchCdar15SupplementResult Check(byte[] xml, French15CodeLists? lists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var documents = root.Elements(Rsm + "AcknowledgementDocument").Take(2).ToArray();
            if (root.Name != Rsm + "CrossDomainAcknowledgementAndResponse" || documents.Length != 1)
                return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR acknowledgement is missing or ambiguous.", "FR-PPF-G7-30")]);
            var measures = documents[0].Elements(Ram + "ReferenceReferencedDocument")
                .Elements(Ram + "SpecifiedDocumentStatus").Elements(Ram + "SpecifiedDocumentCharacteristic")
                .Elements(Ram + "ValueMeasure").Take(10001).ToArray();
            var complete = measures.Length <= 10000;
            var issues = new List<Issue>();
            foreach (var measure in measures.Take(10000))
            {
                var unit = (string?)measure.Attribute("unitCode");
                if (measure.HasElements || string.IsNullOrWhiteSpace(unit) || lists?.HasList("unit") != true)
                { complete = false; continue; }
                if (!lists.Contains("unit", unit))
                {
                    if (issues.Count >= 999) { complete = false; break; }
                    issues.Add(new Issue("france-cdar-1.5", "error", "The public-platform measurement unit is not in the trusted unit list.", "FR-PPF-G7-30"));
                }
            }
            if (!complete) issues.Add(new Issue("france-cdar-1.5", "information", "A measurement unit or trusted unit list is missing or ambiguous.", "FR-PPF-G7-30"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-cdar-1.5", "information", "The CDAR measurement units could not be checked.", "FR-PPF-G7-30")]);
        }
    }
}
