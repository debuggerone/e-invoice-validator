// Checks caller-classified invoice notes against AFNOR 1.5 subject assignments.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Meaning independently assigned by a caller to an invoice note.</summary>
public enum FrenchNoteMeaning
{
    Unknown,
    FactoringSubrogation,
    GeneralInformation,
    PublicSectorProcessing,
    SupplierRemarks,
    LegalInformation,
    CustomsInformation,
    EnvironmentalContribution,
    ExpectedProcessing,
    Other
}

/// <summary>An invoice note subject and its caller-assigned business meaning.</summary>
public sealed record FrenchClassifiedNote15(string? SubjectCode, FrenchNoteMeaning Meaning);

/// <summary>Caller-authenticated note classifications bound to the exact source invoice.</summary>
public sealed record FrenchNoteMeaning15Evidence(string InputSha256, IReadOnlyDictionary<int, FrenchNoteMeaning> Meanings);

/// <summary>Result of checking supplied note classifications, not automatic interpretation of free text.</summary>
public sealed record FrenchNoteMeaning15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks the explicit subject assignments in BR-FR-07.</summary>
public static class FrenchNoteMeaning15
{
    /// <summary>Checks note positions only when the evidence matches the captured invoice bytes.</summary>
    public static FrenchNoteMeaning15Result CheckInvoiceXmlWithEvidence(byte[] xml, FrenchNoteMeaning15Evidence evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        var snapshot = (byte[])xml.Clone();
        if (evidence.InputSha256 is null || evidence.InputSha256.Length != 64 || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
            evidence.Meanings is null || evidence.Meanings.Any(pair => !Enum.IsDefined(pair.Value)) ||
            !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Security.Cryptography.SHA256.HashData(snapshot), Convert.FromHexString(evidence.InputSha256)))
            return new(false, [new Issue("france-note-context-1.5", "information", "Note classifications do not match the captured invoice.")]);
        return CheckInvoiceXml(snapshot, evidence.Meanings);
    }
    /// <summary>Checks caller classifications keyed by the zero-based invoice-note position in the XML.</summary>
    /// <remarks>The caller is responsible for classifying the notes in this exact document; unclassified notes remain incomplete.</remarks>
    public static FrenchNoteMeaning15Result CheckInvoiceXml(byte[] xml, IReadOnlyDictionary<int, FrenchNoteMeaning> meanings)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(meanings);
        try
        {
            if (meanings.Count > 10_000) throw new InvalidDataException("Too many note classifications.");
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            string?[] subjects;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length != 1) throw new InvalidDataException("Ambiguous invoice document.");
                subjects = documents[0].Elements(ram + "IncludedNote").Take(10001).Select(note =>
                {
                    var codes = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    if (codes.Length > 1 || codes.Any(code => code.HasElements)) throw new InvalidDataException("Ambiguous note subject.");
                    return (string?)codes.SingleOrDefault();
                }).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                subjects = root.Elements(cbc + "Note").Take(10001).Select(note =>
                {
                    if (note.HasElements) throw new InvalidDataException("Mixed content in invoice note.");
                    var text = note.Value;
                    return text.Length >= 5 && text[0] == '#' && text[4] == '#' ? text.Substring(1, 3) : null;
                }).ToArray();
            }
            else throw new InvalidDataException("Expected a CII or UBL invoice.");
            if (subjects.Length > 10_000 || meanings.Keys.Any(index => index < 0 || index >= subjects.Length))
                throw new InvalidDataException("Invalid note classification index.");
            return Check(subjects.Select((subject, index) => new FrenchClassifiedNote15(subject,
                meanings.TryGetValue(index, out var meaning) ? meaning : FrenchNoteMeaning.Unknown)));
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-note-context-1.5", "error", "Invoice notes could not be read unambiguously.")]);
        }
    }

    public static FrenchNoteMeaning15Result Check(IEnumerable<FrenchClassifiedNote15> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var issues = new List<Issue>();
        var complete = true;
        var count = 0;
        foreach (var note in notes)
        {
            if (++count > 10_000 || issues.Count >= 1000)
                return new(false, issues.AsReadOnly());
            ArgumentNullException.ThrowIfNull(note);
            if (note.Meaning == FrenchNoteMeaning.Other) continue;
            var expected = note.Meaning switch
            {
                FrenchNoteMeaning.FactoringSubrogation => "ACC",
                FrenchNoteMeaning.GeneralInformation => "AAI",
                FrenchNoteMeaning.PublicSectorProcessing => "ADN",
                FrenchNoteMeaning.SupplierRemarks => "SUR",
                FrenchNoteMeaning.LegalInformation => "ABL",
                FrenchNoteMeaning.CustomsInformation => "CUS",
                FrenchNoteMeaning.EnvironmentalContribution => "BLU",
                FrenchNoteMeaning.ExpectedProcessing => "BAR",
                _ => null
            };
            if (expected is null)
            {
                complete = false;
                issues.Add(new Issue("france-note-context-1.5", "information", "A note's business meaning was not established.", "BR-FR-07"));
            }
            else if (!string.Equals(note.SubjectCode, expected, StringComparison.Ordinal))
                issues.Add(new Issue("france-note-context-1.5", "error", "The note subject does not match the supplied business meaning.", "BR-FR-07"));
        }
        return new(complete, issues.AsReadOnly());
    }
}
