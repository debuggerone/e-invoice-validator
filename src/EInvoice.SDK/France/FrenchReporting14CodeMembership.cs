// Checks selected 1.4 reporting code-list fields against caller-authenticated 1.4 lists.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14CodeMembership
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits, FrenchReporting14CodeLists? lists)
    {
        var issues = new List<Issue>();
        var complete = true;
        var count = 0;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements().Where(e => e.Name == XName.Get("TransactionsReport") || e.Name == XName.Get("PaymentsReport")).Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var report = reports[0];
            var groups = report.Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            foreach (var group in groups)
            {
                if (report.Name == XName.Get("PaymentsReport"))
                    CheckElements(group.Elements("Payment").Elements("SubTotals").Elements("CurrencyCode"), "currency", "FR-PPF-G1-10");
                else
                {
                    var invoice = group.Name == XName.Get("Invoice");
                    CheckElements(group.Elements(invoice ? "CurrencyCode" : "TransactionsCurrency"), "currency", "FR-PPF-G1-10");
                    if (invoice)
                    {
                        var parties = group.Elements("Seller").Concat(group.Elements("Buyer"));
                        var lines = group.Elements("Line");
                        CheckElements(parties.Elements("PostalAddress").Elements("CountryId")
                            .Concat(group.Elements("Delivery").Elements("Location").Elements("CountryId"))
                            .Concat(lines.Elements("Delivery").Elements("Location").Elements("CountryId")), "country", "FR-PPF-G2-01");
                        foreach (var quantity in lines.Elements("BilledQuantity"))
                        {
                            var unit = quantity.Attribute("UnitCode");
                            if (unit is not null) CheckValue(unit.Value, "unit", "FR-REPORTING-14-TT-63");
                        }
                        foreach (var note in group.Elements("IncludedNote")) CheckNote(note, "Subject", "Content", true);
                        foreach (var note in lines.Elements("Note")) CheckNote(note, "Code", "Comment", false);
                    }
                }
                if (count > 10000 || issues.Count >= 998) { complete = false; break; }
            }
            void CheckElements(IEnumerable<XElement> fields, string list, string rule)
            {
                foreach (var field in fields)
                {
                    if (field.HasElements || field.Attributes().Any(a => !a.IsNamespaceDeclaration)) { complete = false; continue; }
                    CheckValue(field.Value, list, rule);
                    if (count > 10000 || issues.Count >= 998) break;
                }
            }
            void CheckValue(string value, string list, string rule)
            {
                if (++count > 10000 || issues.Count >= 998) { complete = false; return; }
                if (string.IsNullOrWhiteSpace(value)) issues.Add(new Issue("france-reporting-1.4", "error", "A present reporting code must not be empty.", rule));
                else if (lists?.HasList(list) != true || !lists.IsComplete(list)) complete = false;
                else if (!lists.Contains(list, value)) issues.Add(new Issue("france-reporting-1.4", "error", "A reporting code is not in the authenticated 1.4 list.", rule));
            }
            void CheckNote(XElement note, string subjectName, string contentName, bool header)
            {
                var subjects = note.Elements(subjectName).Take(2).ToArray();
                if (subjects.Length > 1 || subjects.Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration))) { complete = false; return; }
                if (subjects.Length == 0) return;
                CheckValue(subjects[0].Value, "noteSubject", "FR-PPF-G1-52");
                if (count > 10000 || issues.Count >= 998) { complete = false; return; }
                if (!header || subjects[0].Value != "TXD") return;
                var content = note.Elements(contentName).Take(2).ToArray();
                if (content.Length > 1 || content.Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration))) { complete = false; return; }
                if (content.Length == 0 || content[0].Value != "Membre d'un assujetti unique")
                    issues.Add(new Issue("france-reporting-1.4", "error", "A TXD invoice note requires the specified taxable-entity wording.", "FR-PPF-G1-52"));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Applicable reporting code lists or fields are unavailable or ambiguous."));
        return new(complete, issues.AsReadOnly());
    }
}
