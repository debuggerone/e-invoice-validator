using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Recognizes the ADN/B2G invoice note as a positive Chorus Pro processing indication.</summary>
public static class FrenchChorusScope15
{
    /// <returns>True when the note establishes B2G, false when no such note is present, or null when the notes cannot be assessed.</returns>
    public static bool? IsB2gIndicated(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var docs = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (docs.Length != 1) return null;
                var notes = docs[0].Elements(ram + "IncludedNote").Take(10001).ToArray();
                if (notes.Length > 10000) return null;
                var ambiguous = false;
                foreach (var note in notes)
                {
                    var subjects = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    if (subjects.Length > 1 || subjects.Any(x => x.HasElements)) { ambiguous = true; continue; }
                    if (subjects.Length == 0 || subjects[0].Value != "ADN") continue;
                    var contents = note.Elements(ram + "Content").Take(2).ToArray();
                    if (contents.Length != 1 || contents[0].HasElements) { ambiguous = true; continue; }
                    if (contents[0].Value == "B2G") return true;
                }
                return ambiguous ? null : false;
            }
            if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var notes = root.Elements(cbc + "Note").Take(10001).ToArray();
                if (notes.Length > 10000) return null;
                var ambiguous = false;
                foreach (var note in notes)
                {
                    if (note.HasElements) { ambiguous = true; continue; }
                    if (note.Value == "#ADN#B2G") return true;
                }
                return ambiguous ? null : false;
            }
            return null;
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return null; }
    }
}
