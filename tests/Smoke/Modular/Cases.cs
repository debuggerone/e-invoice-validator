using System.Text;
using EInvoice.Core;
using EInvoice.SDK.Invoices;
using EInvoice.Profiles;
using EInvoice.Testing;
using EInvoice.Validation;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace SmokeCases.Modular;

internal static class Cases
{
    internal static int Run(Action<bool, string> check)
    {
        var invoice = new XmlInvoiceFormatAdapter("ubl", InvoiceSyntax.UblInvoice);
        var credit = new XmlInvoiceFormatAdapter("credit", InvoiceSyntax.UblCreditNote);
        var registry = new InvoiceFormatRegistry([invoice, credit]);
        var source = Encoding.UTF8.GetBytes(SmokeCases.Documents.Cases.UblInvoice);
        var read = registry.Get("ubl").Read(source);
        check(read.Succeeded && read.Document?.Syntax == InvoiceSyntax.UblInvoice, "Registered UBL adapter reads an invoice");
        check(!registry.Get("credit").Read(source).Succeeded, "An explicitly selected format does not fall back");
        var duplicateRejected = false;
        try { _ = new InvoiceFormatRegistry([invoice, invoice]); }
        catch (ArgumentException) { duplicateRejected = true; }
        var unknownRejected = false;
        try { _ = registry.Get("unknown"); }
        catch (KeyNotFoundException) { unknownRejected = true; }
        check(duplicateRejected && unknownRejected, "Format registration rejects duplicates and unknown IDs");
        check(Type.GetType("EInvoice.SDK.Invoices.InvoiceDocument, EInvoice.SDK") == typeof(InvoiceDocument) &&
            Type.GetType("EInvoice.SDK.France.FrenchLifecycleStatusCatalog, EInvoice.SDK") == typeof(EInvoice.SDK.France.FrenchLifecycleStatusCatalog) &&
            Type.GetType("EInvoice.SDK.Hybrid.HybridInvoiceReader, EInvoice.SDK") == typeof(EInvoice.SDK.Hybrid.HybridInvoiceReader),
            "Umbrella forwards moved public types");
        check(typeof(InvoiceDocument).Assembly.GetName().Name == "EInvoice.Core" &&
            typeof(EInvoice.SDK.France.FrenchLifecycleStatusCatalog).Assembly.GetName().Name == "EInvoice.Countries.France" &&
            typeof(EInvoice.SDK.Hybrid.HybridInvoiceReader).Assembly.GetName().Name == "EInvoice.Pdf" &&
            typeof(EInvoice.SDK.Edifact.EdifactInvoic).Assembly.GetName().Name == "EInvoice.Edifact",
            "Invoice, France, PDF and EDIFACT implementations have distinct owners");
        check(Type.GetType("EInvoice.Validation.Validator, EInvoice.Validation") == typeof(Validator) &&
            Type.GetType("EInvoice.Validation.Issue, EInvoice.Validation") == typeof(Issue) &&
            Type.GetType("EInvoice.Validation.SaxonSchematron, EInvoice.Validation") == typeof(SaxonSchematron),
            "Validation umbrella forwards its prior public types");

        const string invoiceNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        const string commonNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var schemas = new XmlSchemaSet();
        using (var reader = XmlReader.Create(new StringReader($"<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' targetNamespace='{invoiceNs}' elementFormDefault='qualified'><xs:element name='Invoice'><xs:complexType><xs:sequence><xs:any namespace='##other' processContents='skip' minOccurs='0' maxOccurs='unbounded'/></xs:sequence></xs:complexType></xs:element></xs:schema>")))
            schemas.Add(invoiceNs, reader);
        var generic = new ProfileIdentity(InvoiceSyntax.UblInvoice, "urn:sample:invoice", null);
        var specific = generic with { ProcessId = "process-a" };
        var rules = new ProfileRuleRegistry([
            new ProfileRuleBundle(generic, "rules-1", schemas, ["generic"], true),
            new ProfileRuleBundle(specific, "rules-1", schemas, ["specific"])]);
        var package = new LoadedRulePackage(rules, "sample", "rules-1", new string('0', 64));
        var key = new ProfileKey("sample-standard", "sample-country", "generic", "rules-1");
        var catalog = new ProfileCatalog([new RegisteredProfile(key, generic, package)]);
        var xml = Encoding.UTF8.GetBytes($"<Invoice xmlns='{invoiceNs}' xmlns:cbc='{commonNs}'><cbc:CustomizationID>urn:sample:invoice</cbc:CustomizationID><cbc:ProfileID>process-a</cbc:ProfileID></Invoice>");
        var selected = catalog.Validate(key, xml, new Validator(new NamedSchematron()));
        check(selected.Issues.Any(i => i.Rule == "generic") && !selected.Issues.Any(i => i.Rule == "specific"),
            "Selected process-independent registration does not switch to a more specific registration");
        var cases = new[] { new ValidationCase("valid", [1], ExpectedValidationOutcome.Valid),
            new ValidationCase("failure", [2], ExpectedValidationOutcome.Incomplete) };
        var results = ValidationCaseRunner.Run(cases, bytes => bytes[0] == 1 ? new Result([], true) : throw new InvalidOperationException("private data"));
        check(results[0].Matches && !results[1].Matches && results[1].Actual is null && !results[1].Error!.Contains("private data", StringComparison.Ordinal),
            "Reusable case runner distinguishes validation from execution failure and omits exception contents");
        var duplicatesRejected = false;
        try { _ = ValidationCaseRunner.Run([cases[0], cases[0]], _ => new Result([], true)); }
        catch (ArgumentException) { duplicatesRejected = true; }
        check(duplicatesRejected, "Reusable case runner rejects duplicate case identities");
        return 9;
    }

    private sealed class NamedSchematron : ISchematron
    {
        public XDocument Evaluate(byte[] xml, string trustedStylesheet) =>
            XDocument.Parse($"<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'><svrl:failed-assert id='{trustedStylesheet}'/></svrl:schematron-output>");
    }
}
