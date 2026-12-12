// Checks environmental-tax BLU notes using report-bound business facts.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Environmental-tax facts indexed over header notes followed by line notes, in report order.</summary>
public sealed record FrenchReportingEcoNoteEvidence(string InputSha256, IReadOnlyDictionary<int, bool> IsEnvironmentalTaxByNote);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks the G1.52 wording of BLU notes identified by authenticated facts as environmental tax.</summary>
    public static FrenchReporting15Result CheckEcoNotes(byte[] xml, FrenchReportingEcoNoteEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            if (evidence is not null && (evidence.IsEnvironmentalTaxByNote is null || evidence.IsEnvironmentalTaxByNote.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var invoices = reports[0].Elements("Invoice");
            var notes = invoices.Elements("IncludedNote").Select(n => (Note: n, Subject: "Subject", Content: "Content"))
                .Concat(invoices.Elements("Line").Elements("Note").Select(n => (Note: n, Subject: "Code", Content: "Comment"))).Take(10001).ToArray();
            if (notes.Length > 10000) throw new InvalidDataException();
            if (evidence?.IsEnvironmentalTaxByNote.Keys.Any(i => i < 0 || i >= notes.Length) == true) complete = false;
            for (var i = 0; i < notes.Length; i++)
            {
                var (note, subjectName, contentName) = notes[i];
                var subjects = note.Elements(subjectName).Take(2).ToArray();
                if (subjects.Length > 1 || subjects.Any(x => x.HasElements)) { complete = false; continue; }
                if (subjects.Length == 0 || subjects[0].Value != "BLU")
                {
                    if (evidence?.IsEnvironmentalTaxByNote.ContainsKey(i) == true) complete = false;
                    continue;
                }
                if (evidence is null || !evidence.IsEnvironmentalTaxByNote.TryGetValue(i, out var environmental)) { complete = false; continue; }
                if (!environmental) continue;
                var contents = note.Elements(contentName).Take(2).ToArray();
                if (contents.Length > 1 || contents.Any(x => x.HasElements)) { complete = false; continue; }
                var content = contents.SingleOrDefault()?.Value ?? "";
                if (!content.Contains("Eco-participation (L. 541-10 du code de l'environnement)", StringComparison.Ordinal) &&
                    !content.Contains("Eco-contribution DEEE", StringComparison.Ordinal))
                    issues.Add(new Issue("france-reporting-1.5", "error", "An environmental-tax BLU note must contain the prescribed wording.", "FR-PPF-G1-52"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Environmental-tax note facts are missing, ambiguous or do not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
