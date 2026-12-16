// SPDX-License-Identifier: MIT
// Explain existing findings without changing the validator's decision.
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.Diagnostics;

public enum Language { English, German }

public sealed record Finding(string Rule, string Message, string? Severity = null, string? Location = null);

public sealed record Advice(Finding Source, string? BusinessTerm, string Explanation, string? SuggestedFix);

public static class Diagnostics
{
    public static Advice Explain(Finding finding, Language language = Language.English)
    {
        ArgumentNullException.ThrowIfNull(finding);
        bool de = language == Language.German;
        return finding.Rule switch
        {
            "PEPPOL-EN16931-R010" => new(finding, "BT-49",
                de ? "Die elektronische Adresse des Käufers fehlt." : "The buyer's electronic address is missing.",
                de ? "Empfängeradresse und Kennungsschema prüfen. Eine Kontakt-E-Mail allein genügt nicht." :
                    "Check the buyer endpoint and its identifier scheme. A contact email alone is insufficient."),
            "PEPPOL-EN16931-R020" => new(finding, "BT-34",
                de ? "Die elektronische Adresse des Verkäufers fehlt." : "The seller's electronic address is missing.",
                de ? "Elektronische Absenderadresse mit dem passenden Kennungsschema hinterlegen." :
                    "Supply the seller endpoint and its identifier scheme."),
            "PEPPOL-EN16931-R008" => new(finding, null,
                de ? "Das markierte XML-Element ist leer." : "The indicated XML element is empty.",
                de ? "Pflichtfelder ausfüllen. Vor dem Entfernen prüfen, ob Schema und Profil das Element verlangen." :
                    "Fill mandatory fields. Check schema and profile requirements before removing the element."),
            "PEPPOL-EN16931-R120" => new(finding, "BT-131",
                de ? "Der Nettobetrag der Position weicht von der Berechnung ab." : "The line net amount differs from the calculation.",
                de ? "Menge × Nettopreis ÷ Preisbasismenge + Zuschläge − Nachlässe der Position prüfen." :
                    "Check quantity × net price ÷ price base quantity + line charges − line allowances."),
            "BR-06" => new(finding, "BT-27",
                de ? "Der Verkäufername fehlt." : "The seller name is missing.",
                de ? "Den vollständigen rechtlichen Namen des Verkäufers eintragen." : "Enter the seller's full legal name."),
            "BR-CO-10" => new(finding, "BT-106",
                de ? "Die Positionssumme stimmt nicht." : "The invoice line total is inconsistent.",
                de ? "Die Nettobeträge aller Positionen addieren und mit BT-106 vergleichen." :
                    "Compare the sum of all line net amounts with BT-106."),
            "BR-CO-15" => new(finding, "BT-112",
                de ? "Der Bruttobetrag stimmt nicht." : "The invoice total including VAT is inconsistent.",
                de ? "Nettosumme und Umsatzsteuer in Rechnungswährung addieren und mit BT-112 vergleichen." :
                    "Add the net total and VAT in invoice currency and compare with BT-112."),
            _ => new(finding, null, finding.Message, null)
        };
    }

    public static IReadOnlyList<Advice> ReadSvrl(Stream input, Language language = Language.English)
    {
        ArgumentNullException.ThrowIfNull(input);
        XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8_000_000
        });
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "schematron-output" ||
            reader.NamespaceURI != svrl.NamespaceName)
            throw new InvalidDataException("Expected an SVRL report.");
        var result = new List<Advice>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != svrl.NamespaceName ||
                reader.LocalName is not ("failed-assert" or "successful-report")) continue;
            using var subtree = reader.ReadSubtree();
            var node = XElement.Load(subtree);
            var message = string.Join(" ", node.Elements(svrl + "text").Select(t => t.Value.Trim()));
            var finding = new Finding((string?)node.Attribute("id") ?? "", message,
                (string?)node.Attribute("flag") ?? (string?)node.Attribute("role"), (string?)node.Attribute("location"));
            result.Add(Explain(finding, language));
        }
        return result;
    }
}
