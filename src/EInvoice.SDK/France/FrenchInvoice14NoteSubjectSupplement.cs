using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 required and unique invoice note subjects and text presence, not text meaning.</summary>
public static class FrenchInvoice14NoteSubjectSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] notes;
            if (isCii)
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length > 1) return Incomplete();
                notes = documents.Elements(ram + "IncludedNote").Take(10001).ToArray();
            }
            else notes = root.Elements(cbc + "Note").Take(10001).ToArray();
            if (notes.Length > 10000) return Incomplete();
            string[] subjects = ["PMT", "PMD", "AAB", "TXD"];
            var counts = subjects.ToDictionary(code => code, _ => 0, StringComparer.Ordinal);
            var missingContent = new HashSet<string>(StringComparer.Ordinal);
            var unknown = false;
            foreach (var note in notes)
            {
                if (isCii)
                {
                    var codes = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    if (codes.Length > 1 || codes.Any(code => code.HasElements)) { unknown = true; continue; }
                    if (codes.Length == 1 && counts.ContainsKey(codes[0].Value))
                    {
                        var subject = codes[0].Value;
                        counts[subject]++;
                        if (subject != "TXD")
                        {
                            var content = note.Elements(ram + "Content").Take(2).ToArray();
                            if (content.Length > 1 || content.Any(text => text.HasElements)) unknown = true;
                            else if (content.Length == 0 || string.IsNullOrWhiteSpace(content[0].Value)) missingContent.Add(subject);
                        }
                    }
                }
                else
                {
                    if (note.HasElements) { unknown = true; continue; }
                    // The published UBL assertion permits more than one tagged
                    // note in a single text field and counts every occurrence.
                    foreach (var subject in subjects)
                    {
                        var marker = "#" + subject + "#";
                        var index = 0;
                        while ((index = note.Value.IndexOf(marker, index, StringComparison.Ordinal)) >= 0)
                        {
                            counts[subject]++;
                            index += marker.Length;
                            if (subject != "TXD")
                            {
                                var end = note.Value.Length;
                                foreach (var other in subjects)
                                {
                                    var next = note.Value.IndexOf("#" + other + "#", index, StringComparison.Ordinal);
                                    if (next >= 0 && next < end) end = next;
                                }
                                if (string.IsNullOrWhiteSpace(note.Value[index..end])) missingContent.Add(subject);
                            }
                        }
                    }
                }
            }
            var issues = new List<Issue>();
            if (!unknown && subjects.Take(3).Any(subject => counts[subject] == 0))
                issues.Add(new Issue("france-invoice-1.4", "error", "Invoice notes require subjects PMT, PMD and AAB.", "BR-FR-05"));
            if (missingContent.Count > 0)
                issues.Add(new Issue("france-invoice-1.4", "error", "A required invoice note has no text.", "BR-FR-05"));
            if (subjects.Any(subject => counts[subject] > 1))
                issues.Add(new Issue("france-invoice-1.4", "error", "Invoice note subjects PMT, PMD, AAB and TXD must each be unique.", "BR-FR-06"));
            if (unknown) issues.Add(new Issue("france-invoice-1.4", "information", "Some invoice note subjects are ambiguous."));
            return new(!unknown, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Invoice note subjects could not be assessed unambiguously.")]);
}
