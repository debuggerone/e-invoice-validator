// Checks profile registry selection and validation result handling.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
namespace SmokeCases.Profiles;

internal static class RegistryCases
{
    private sealed class Stub : ISchematron
    {
        public List<string> Calls { get; } = new();
        public XDocument Evaluate(byte[] xml, string sheet)
        {
            Calls.Add(sheet);
            return XDocument.Parse("""<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"/>""");
        }
    }
    private sealed class LevelStub : ISchematron
    {
        public XDocument Evaluate(byte[] xml, string sheet) => XDocument.Parse("""<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><svrl:failed-assert id="TEST-LEVEL" flag="fatal"><svrl:text>Test</svrl:text></svrl:failed-assert></svrl:schematron-output>""");
    }
    internal static int Run(Action<bool, string> check)
    {
        const string ns = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        const string cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader($"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}"><xs:element name="Invoice"><xs:complexType><xs:sequence><xs:any namespace="{cbc}" processContents="skip" minOccurs="1" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:schema>""")))
            schemas.Add(null, reader);
        byte[] Xml(string spec = "urn:test:spec", string? process = "urn:test:process", string root = "Invoice", string rootNs = ns) => System.Text.Encoding.UTF8.GetBytes($"<{root} xmlns='{rootNs}' xmlns:c='{cbc}'><c:CustomizationID>{spec}</c:CustomizationID>" + (process is null ? "" : $"<c:ProfileID>{process}</c:ProfileID>") + $"</{root}>");
        var identity = new ProfileIdentity(InvoiceSyntax.UblInvoice, "urn:test:spec", "urn:test:process");
        var first = new ProfileRuleBundle(identity, "v1", schemas, ["first"]);
        var second = new ProfileRuleBundle(identity, "v2", schemas, ["second"]);
        var engine = new Stub();
        var validator = new Validator(engine);
        var registry = new ProfileRuleRegistry([first, second]);
        check(registry.Validate(Xml(), "v1", validator).IsValid && engine.Calls.SequenceEqual(["first"]), "Registry exact v1");
        engine.Calls.Clear();
        check(registry.Validate(Xml(), "v2", validator).IsValid && engine.Calls.SequenceEqual(["second"]), "Registry exact v2");
        engine.Calls.Clear();
        (string Name, byte[] Xml, string Version)[] rejected = [
         ("unknown version",Xml(),"v3"),("blank version",Xml(),""),("version case",Xml(),"V1"),
   ("unknown spec",Xml("urn:unknown"),"v1"),("spec case",Xml("urn:test:SPEC"),"v1"),
   ("spec suffix",Xml("urn:test:spec:extra"),"v1"),("spec whitespace",Xml(" urn:test:spec"),"v1"),
   ("wrong process",Xml(process:"urn:other"),"v1"),("missing process",Xml(process:null),"v1"),
   ("wrong syntax",Xml(root:"CreditNote",rootNs:"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"),"v1"),
   ("malformed XML",System.Text.Encoding.UTF8.GetBytes("<Invoice>"),"v1")
        ];
        foreach (var item in rejected)
        {
            var result = registry.Validate(item.Xml, item.Version, validator);
            check(!result.IsValid && !result.Complete && result.Issues.Count > 0 && engine.Calls.Count == 0, "Registry rejects " + item.Name);
        }
        bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException) { return true; }
        }
        check(Throws(() => new ProfileRuleRegistry([first, first])), "Registry duplicate");
        check(Throws(() => new ProfileRuleRegistry([first with { Version = "" }])), "Registry missing version");
        check(Throws(() => new ProfileRuleRegistry([first with { Stylesheets = [] }])), "Registry missing stylesheets");
        check(Throws(() => new ProfileRuleRegistry([first with { Schemas = new XmlSchemaSet() }])), "Registry missing schemas");
        var mutable = new List<string> { "original" };
        var isolated = new ProfileRuleRegistry([first with { Stylesheets = mutable }]);
        mutable[0] = "changed";
        check(isolated.Validate(Xml(), "v1", validator).IsValid && engine.Calls.SequenceEqual(["original"]), "Registry snapshots stylesheet list");
        var levels = new Dictionary<string, string> { { "TEST-LEVEL", "warning" } };
        var levelRegistry = new ProfileRuleRegistry([first with { SeverityOverrides = levels }, second]);
        levels["TEST-LEVEL"] = "error";
        var levelValidator = new Validator(new LevelStub());
        var downgraded = levelRegistry.Validate(Xml(), "v1", levelValidator);
        check(downgraded.IsValid && downgraded.Issues.Single().Severity == "warning", "Registry snapshots profile severity overrides");
        var originalLevel = levelRegistry.Validate(Xml(), "v2", levelValidator);
        check(!originalLevel.IsValid && originalLevel.Issues.Single().Severity == "error", "Registry severity does not leak to another version");
        var infoRegistry = new ProfileRuleRegistry([first with { SeverityOverrides = new Dictionary<string, string> { { "TEST-LEVEL", "information" } } }]);
        check(infoRegistry.Validate(Xml(), "v1", levelValidator).IsValid, "Registry information is non-blocking");
        check(Throws(() => new ProfileRuleRegistry([first with { SeverityOverrides = new Dictionary<string, string> { { "TEST-LEVEL", "unknown" } } }])), "Registry rejects unknown severity override");
        var independent = first with
        {
            Identity = identity with
            {
                ProcessId = null
            },
            IgnoreProcessId = true,
            Stylesheets = new[] { "generic" }
        };
        var combined = new ProfileRuleRegistry([first, independent]);
        check(combined.RegistrationDetails.Count == 2 && combined.RegistrationDetails.Any(x => x.Identity == independent.Identity && x.IgnoreProcessId) &&
            combined.RegistrationDetails.Any(x => x.Identity == first.Identity && !x.IgnoreProcessId),
            "Runtime discovery distinguishes exact and process-independent registrations");
        var capabilities = new EInvoice.SDK.EInvoiceSdk(combined, validator).GetCapabilities();
        check(capabilities.Profiles.Count == 2 && capabilities.InvoiceSyntaxes.Contains("UblInvoice") &&
            capabilities.PdfAdapters.Contains("VeraPdfValidator") && capabilities.TransportAdapters.Contains("Peppol.Client") &&
            capabilities.PdfA3Levels.SequenceEqual(["3a", "3b", "3u"]) && capabilities.HybridJurisdictions.SequenceEqual(["factur-x", "germany"]) &&
            capabilities.ProvisioningAdapters.Contains("OfflineRuntime") && capabilities.HtmlRendering,
            "SDK capabilities expose profiles and configurable adapters");
        check(capabilities.InputFormats.SequenceEqual(["invoice-json-v1", "invoice-xml", "pdf"]) &&
            capabilities.OutputFormats.SequenceEqual(["json", "invoice-xml", "hybrid-pdf", "html"]) &&
            capabilities.Profiles.Any(p => p.Identity == independent.Identity && p.IgnoreProcessId),
            "SDK format inventory and process-independent profile are explicit");
        var multiVersion = new EInvoice.SDK.EInvoiceSdk(registry, validator).GetCapabilities();
        check(multiVersion.Profiles.Select(p => p.Version).OrderBy(v => v).SequenceEqual(["v1", "v2"]),
            "SDK capabilities include all selectable registered versions");
        var failedJson = new EInvoice.SDK.EInvoiceSdk(combined, validator).IssueJson("{}"u8.ToArray(), "v1");
        check(!failedJson.Succeeded && failedJson.Xml is null && !failedJson.Validation.Complete,
            "SDK JSON issuance returns no XML for invalid input");
        engine.Calls.Clear();
        check(combined.Validate(Xml(), "v1", validator).IsValid && engine.Calls.SequenceEqual(["first"]), "Exact process registration takes precedence");
        engine.Calls.Clear();
        check(combined.Validate(Xml(process: "urn:other"), "v1", validator).IsValid && engine.Calls.SequenceEqual(["generic"]), "Explicitly process-independent UBL registration applies");
        check(Throws(() => new ProfileRuleRegistry([first with { IgnoreProcessId = true }])), "Process-independent registration requires null process");
        return 27;
    }
}
