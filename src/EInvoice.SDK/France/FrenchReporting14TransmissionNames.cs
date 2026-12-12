// Checks the 1.4 semantic cardinality and length of transmission party names.
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14TransmissionNames
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var documents = root.Elements("ReportDocument").Take(2).ToArray();
            if (documents.Length != 1) throw new InvalidDataException();
            CheckName("Sender", "TT-9");
            CheckName("Issuer", "TT-14");
            void CheckName(string party, string field)
            {
                var parties = documents[0].Elements(party).Take(2).ToArray();
                if (parties.Length > 1) { complete = false; return; }
                var names = parties.Elements("Name").Take(2).ToArray();
                if (names.Length > 1 || names.Any(n => n.HasElements || n.Attributes().Any(a => !a.IsNamespaceDeclaration))) { complete = false; return; }
                if (names.Length == 0 || string.IsNullOrWhiteSpace(names[0].Value) || names[0].Value.EnumerateRunes().Count() > 150)
                    issues.Add(new Issue("france-reporting-1.4", "error", $"The required {field} party name must be nonempty and at most 150 characters.", "FR-REPORTING-14-" + field));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Transmission party names could not be assessed unambiguously."));
        return new(complete, issues.AsReadOnly());
    }
}
