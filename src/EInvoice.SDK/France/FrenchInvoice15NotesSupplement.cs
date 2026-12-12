// Checks mandatory and unique French invoice-note subject codes.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated required-note content reviews bound to the exact invoice.</summary>
public sealed record FrenchInvoice15NoteContentEvidence(string InputSha256, IReadOnlyDictionary<string, bool> BySubject);

/// <summary>Checks note presence and uniqueness; does not interpret note content.</summary>
public static class FrenchInvoice15NotesSupplement
{
    /// <summary>Checks reviewed note contents only when the evidence matches the captured source.</summary>
    public static FrenchInvoice15BusinessResult CheckRequiredContentWithEvidence(byte[] xml, FrenchInvoice15NoteContentEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        var snapshot = (byte[])xml.Clone();
        if (evidence.InputSha256 is null || evidence.InputSha256.Length != 64 || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
            evidence.BySubject is null || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Security.Cryptography.SHA256.HashData(snapshot), Convert.FromHexString(evidence.InputSha256)))
        {
            var independent = CheckRequiredContent(snapshot, new Dictionary<string, bool>());
            return new(false, independent.Issues.Concat([new Issue("france-invoice-1.5", "information", "Required-note evidence does not match the captured invoice.", "BR-FR-05")]).ToArray());
        }
        return CheckRequiredContent(snapshot, evidence.BySubject);
    }
    /// <summary>Checks caller-reviewed content of the three mandatory notes in the exact invoice.</summary>
    /// <remarks>The evidence maps PMT, PMD and AAB to whether the corresponding text meets its BR-FR-05 requirement. It must be independently reviewed and authenticated by the caller.</remarks>
    public static FrenchInvoice15BusinessResult CheckRequiredContent(byte[] xml, IReadOnlyDictionary<string, bool> evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        try
        {
            string[] required = ["PMT", "PMD", "AAB"];
            if (evidence.Keys.Any(key => !required.Contains(key, StringComparer.Ordinal)))
                throw new InvalidDataException("Unknown note-content evidence.");
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var notes = new List<(string? Code, string? Text, bool AmbiguousContent)>();
            var ambiguousSubject = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length != 1) throw new InvalidDataException("Ambiguous invoice document.");
                foreach (var note in documents[0].Elements(ram + "IncludedNote"))
                {
                    var codes = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    var contents = note.Elements(ram + "Content").Take(2).ToArray();
                    if (codes.Length > 1 || codes.Any(x => x.HasElements)) { ambiguousSubject = true; continue; }
                    var ambiguousContent = contents.Length > 1 || contents.Any(x => x.HasElements);
                    notes.Add(((string?)codes.SingleOrDefault(), ambiguousContent ? null : (string?)contents.SingleOrDefault(), ambiguousContent));
                }
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                foreach (var note in root.Elements(cbc + "Note"))
                {
                    if (note.HasElements) { ambiguousSubject = true; continue; }
                    var text = note.Value;
                    notes.Add(text.Length >= 5 && text[0] == '#' && text[4] == '#'
                        ? (text.Substring(1, 3), text[5..], false) : (null, text, false));
                }
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            var complete = !ambiguousSubject;
            foreach (var code in required)
            {
                var matching = notes.Where(n => n.Code == code).Take(2).ToArray();
                if (matching.Length != 1 || matching[0].AmbiguousContent) { complete = false; continue; }
                if (string.IsNullOrWhiteSpace(matching[0].Text))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A required invoice note has no content: " + code, "BR-FR-05"));
                else if (ambiguousSubject) complete = false;
                else if (!evidence.TryGetValue(code, out var matches)) complete = false;
                else if (!matches)
                    issues.Add(new Issue("france-invoice-1.5", "error", "The reviewed invoice note does not meet its required content: " + code, "BR-FR-05"));
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Required note content or its review is missing or ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Required note content could not be checked.")]);
        }
    }

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            string?[] subjects;
            IEnumerable<string> contents, lineContents;
            var ambiguousSubject = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length != 1) throw new InvalidDataException("Ambiguous invoice document.");
                subjects = documents[0].Elements(ram + "IncludedNote").Select(note =>
                {
                    var codes = note.Elements(ram + "SubjectCode").Take(2).ToArray();
                    if (codes.Length > 1 || codes.Any(code => code.HasElements)) { ambiguousSubject = true; return null; }
                    return (string?)codes.SingleOrDefault();
                }).ToArray();
                contents = documents[0].Elements(ram + "IncludedNote").SelectMany(note => note.Elements(ram + "Content")).Select(content => content.Value);
                lineContents = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(transaction => transaction.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                    .SelectMany(line => line.Elements(ram + "AssociatedDocumentLineDocument")).SelectMany(document => document.Elements(ram + "IncludedNote"))
                    .SelectMany(note => note.Elements(ram + "Content")).Select(content => content.Value);
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                subjects = root.Elements(cbc + "Note").Select(note =>
                {
                    if (note.HasElements) { ambiguousSubject = true; return null; }
                    var text = note.Value;
                    return text.Length >= 5 && text[0] == '#' && text[4] == '#' ? text.Substring(1, 3) : null;
                }).ToArray();
                contents = root.Elements(cbc + "Note").Select(note => note.Value.Length >= 5 && note.Value[0] == '#' && note.Value[4] == '#'
                    ? note.Value[5..] : note.Value);
                lineContents = root.Elements().Where(line => line.Name == cac + "InvoiceLine" || line.Name == cac + "CreditNoteLine")
                    .SelectMany(line => line.Elements(cbc + "Note")).Select(note => note.Value);
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var issues = new List<Issue>();
            if (!ambiguousSubject && new[] { "PMT", "PMD", "AAB" }.Any(required => !subjects.Any(subject => string.Equals(subject, required, StringComparison.Ordinal))))
                issues.Add(new Issue("france-invoice-1.5", "error", "Invoice notes require subject codes PMT, PMD and AAB.", "BR-FR-05"));
            if (new[] { "PMT", "PMD", "AAB", "TXD" }.Any(subject => subjects.Count(value => value == subject) > 1))
                issues.Add(new Issue("france-invoice-1.5", "error", "Invoice note subject codes PMT, PMD, AAB and TXD must not repeat.", "BR-FR-06"));
            if (ambiguousSubject)
                issues.Add(new Issue("france-invoice-1.5", "information", "At least one invoice note subject is ambiguous."));
            if (contents.Any(content => FrenchBoundedXml.ExceedsCharacterLimit(content, 1024)))
                issues.Add(new Issue("france-invoice-1.5", "information", "An invoice note exceeds the reporting-flow limit and requires the specified mapping.", "AFNOR-1.5-LENGTH-BT-22"));
            if (lineContents.Any(content => FrenchBoundedXml.ExceedsCharacterLimit(content, 1024)))
                issues.Add(new Issue("france-invoice-1.5", "information", "An invoice line note exceeds the reporting-flow limit and requires the specified mapping.", "AFNOR-1.5-LENGTH-BT-127"));
            return new(!issues.Any(issue => issue.Severity == "information"), issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Invoice note subjects could not be checked.")]);
        }
    }
}
