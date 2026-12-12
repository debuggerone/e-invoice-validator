// Resolves caller processing context and mapped B2B notes without selecting ambiguous values.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchInvoice15B2bContext
{
    internal static bool? Resolve(XElement root, bool? supplied)
    {
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var indicated = false;
        var ambiguous = false;
        if (root.Name == cii + "CrossIndustryInvoice")
        {
            var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
            if (documents.Length > 1) ambiguous = true;
            else if (documents.Length == 1)
            {
                var notes = documents[0].Elements(ram + "IncludedNote").Take(10001).ToArray();
                if (notes.Length > 10000) ambiguous = true;
                else foreach (var note in notes)
                {
                    var subjects = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    if (subjects.Length > 1 || subjects.Any(x => x.HasElements)) { ambiguous = true; continue; }
                    if (subjects.Length != 1 || subjects[0].Value != "BAR") continue;
                    var contents = note.Elements(ram + "Content").Take(2).ToArray();
                    if (contents.Length > 1 || contents.Any(x => x.HasElements)) { ambiguous = true; continue; }
                    if (contents.Length == 1 && contents[0].Value == "B2B") indicated = true;
                }
            }
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            var notes = root.Elements(cbc + "Note").Take(10001).ToArray();
            if (notes.Length > 10000) ambiguous = true;
            else foreach (var note in notes)
            {
                if (note.HasElements) ambiguous = true;
                else if (note.Value == "#BAR#B2B") indicated = true;
            }
        }
        else return null;
        if (indicated && supplied == false) return null;
        if (indicated || supplied == true) return true;
        return ambiguous ? null : supplied;
    }
}
