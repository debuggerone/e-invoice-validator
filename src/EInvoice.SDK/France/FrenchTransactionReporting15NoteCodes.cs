// Checks reporting note subject codes using a caller-trusted UNTDID code list.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks invoice and line note subjects against a trusted subject-code list.</summary>
    public static FrenchReporting15Result CheckNoteSubjects(byte[] xml, French15CodeLists? codeLists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var invoices = reports[0].Elements("Invoice");
            var notes = invoices.Elements("IncludedNote").Select(note => (Note: note, SubjectName: "Subject"))
                .Concat(invoices.Elements("Line").Elements("Note").Select(note => (Note: note, SubjectName: "Code")))
                .Take(10001).ToArray();
            if (notes.Length > 10000) throw new InvalidDataException();
            foreach (var (note, subjectName) in notes)
            {
                var subjects = note.Elements(subjectName).Take(2).ToArray();
                if (subjects.Length > 1)
                {
                    if (subjectName == "Subject")
                        issues.Add(new Issue("france-reporting-1.5", "error", "An invoice note cannot contain multiple subject codes.", "FR-PPF-G1-51"));
                    else
                        complete = false;
                    if (issues.Count >= 998) { complete = false; break; }
                    continue;
                }
                if (subjects.Any(s => s.HasElements)) { complete = false; continue; }
                if (subjects.Length == 0) continue;
                if (string.IsNullOrWhiteSpace(subjects[0].Value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "A reporting note subject must not be empty.", "FR-PPF-G1-52"));
                else if (codeLists?.HasList("noteSubject") != true) complete = false;
                else if (!codeLists.Contains("noteSubject", subjects[0].Value))
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting note subject is not in the trusted code list.", "FR-PPF-G1-52"));
                if (subjectName == "Subject" && subjects[0].Value == "TXD")
                {
                    var contents = note.Elements("Content").Take(2).ToArray();
                    if (contents.Length > 1 || contents.Any(c => c.HasElements)) complete = false;
                    else if (contents.Length == 0 || contents[0].Value != "Membre d'un assujetti unique")
                        issues.Add(new Issue("france-reporting-1.5", "error", "The TXD invoice note must state the required taxable-entity wording.", "FR-PPF-G1-52"));
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Note subject codes could not be assessed with the supplied data and trusted list."));
        return new(complete, issues.AsReadOnly());
    }
}
