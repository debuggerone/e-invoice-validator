using System.Globalization;
using System.Text;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class PeppolTimeCases
{
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    internal static void Run(string packageRoot, string version)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        var failures = new List<string>();
        var folder = Path.Combine("tests", "Conformance", "generated", "peppol-bis-billing");
        foreach (var file in new[] { "positive-BIS3_Invoice_positive.xml", "positive-BIS3_Invoice_negativ.xml", "positive-ubl-tc434-creditnote1.xml" })
        {
            var original = XElement.Load(Path.Combine(folder, file));
            var quantityName = Cbc + (original.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity");
            var sign = Math.Sign((decimal)original.Descendants(quantityName).Single());
            var originalPrice = (decimal)original.Descendants(Cbc + "PriceAmount").Single();

            void Verify(string name, XElement root, string expected)
            {
                var xml = Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
                var result = registry.Validate(xml, version, validator);
                var passed = expected switch
                {
                    "valid" => result.IsValid && result.Complete,
                    "xsd" => !result.IsValid && result.Issues.Any(i => i.Stage == "xsd" && i.Severity == "error"),
                    "UBL-CR-006" => result.IsValid && result.Complete && result.Issues.Any(i => i.Rule == expected && i.Severity == "warning"),
                    _ => !result.IsValid && result.Issues.Any(i => i.Rule == expected && i.Severity == "error")
                };
                var label = $"{version} {file} {name} expected {expected}";
                Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {label}: {string.Join(", ", result.Issues.Select(i => i.Rule ?? i.Stage))}");
                if (!passed) failures.Add(label);
            }

            // Preserve all booked totals while changing the unit and the price per unit.
            XElement TimedLine(decimal hours, bool minutes = false)
            {
                var root = new XElement(original);
                var quantity = root.Descendants(quantityName).Single();
                quantity.SetAttributeValue("unitCode", minutes ? "MIN" : "HUR");
                quantity.SetValue(sign * hours * (minutes ? 60 : 1));
                var price = root.Descendants(Cbc + "PriceAmount").Single();
                price.SetValue(decimal.Round(originalPrice / hours, 6));
                if (minutes) price.AddAfterSelf(new XElement(Cbc + "BaseQuantity", new XAttribute("unitCode", "MIN"), 60));
                return root;
            }

            Verify("baseline", original, "valid");
            foreach (var hours in new[] { 1.5m, 1.125m, 0.333333m })
                Verify(hours.ToString(CultureInfo.InvariantCulture) + " HUR", TimedLine(hours), "valid");
            Verify("90 MIN per 60 MIN", TimedLine(1.5m, true), "valid");
            var wrong = TimedLine(1.5m);
            wrong.Descendants(quantityName).Single().SetValue(sign * 1.30m);
            Verify("1.30 is not 90 minutes", wrong, "PEPPOL-EN16931-R120");
            wrong.Descendants(quantityName).Single().Value = "1,5";
            Verify("decimal comma", wrong, "xsd");
            foreach (var time in new[] { "10:15:30", "10:15:30.125Z", "10:15:30.123456+01:00", "10:15:30,125" })
            {
                var root = new XElement(original);
                root.Element(Cbc + "IssueDate")!.AddAfterSelf(new XElement(Cbc + "IssueTime", time));
                Verify(time, root, time.Contains(',') ? "xsd" : "UBL-CR-006");
            }
        }
        if (failures.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, failures));
    }
}
