// Exercise authenticated schema selection separately from structural XML validity.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchLtsPackageCases
{
    private static readonly DateOnly First = new(2026, 1, 1);
    private static readonly DateOnly Last = new(2026, 12, 31);

    internal static void Run(Action<bool, string> check)
    {
        var root = Directory.CreateDirectory(Path.Combine("var", "tests", "fr-lts-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            CheckInvoiceSelection(root, check);
            CheckReportingSelection(root, check);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void CheckInvoiceSelection(string root, Action<bool, string> check)
    {
        const string ns = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        var schema = $"""
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}">
              <xs:element name="Invoice"><xs:complexType><xs:sequence>
                <xs:any namespace="##other" processContents="skip" maxOccurs="unbounded"/>
              </xs:sequence></xs:complexType></xs:element>
            </xs:schema>
            """;
        var definition = CreateDefinition(root, "Invoice", ns, schema) with
        {
            DocumentIdentifiers = ["urn:fixture:invoice"],
            ProcessIdentifiers = ["urn:fixture:process"]
        };
        var validator = Load(root, definition);
        var limits = new XmlInputLimits();
        var invoice = $"""
            <Invoice xmlns="{ns}" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:CustomizationID>urn:fixture:invoice</cbc:CustomizationID>
              <cbc:ProfileID>urn:fixture:process</cbc:ProfileID>
            </Invoice>
            """;
        var bytes = Encoding.UTF8.GetBytes(invoice);
        foreach (var date in new[] { First, Last })
            check(validator.CheckInvoice(bytes, limits, date) is { Complete: true, SchemaConformant: true },
                $"French invoice schema accepts its inclusive assessment boundary {date:yyyy-MM-dd}");
        foreach (var date in new DateOnly?[] { null, First.AddDays(-1), Last.AddDays(1) })
            check(Unbound(validator.CheckInvoice(bytes, limits, date)),
                $"French invoice schema refuses a missing or out-of-period date ({date:yyyy-MM-dd})");

        var dated = validator.WithAssessmentDate(First);
        check(dated.CheckInvoice(bytes, limits).SchemaConformant && Unbound(validator.CheckInvoice(bytes, limits)) &&
              Unbound(dated.CheckInvoice(bytes, limits, Last.AddDays(1))),
            "A selected assessment date neither changes the original validator nor overrides a supplied date");
        foreach (var (before, after) in new[]
        {
            ("urn:fixture:invoice", "urn:fixture:invoice:other"),
            ("urn:fixture:process", "urn:fixture:PROCESS"),
            ("<cbc:ProfileID>urn:fixture:process</cbc:ProfileID>", ""),
            ("</Invoice>", "<cbc:CustomizationID>urn:fixture:invoice</cbc:CustomizationID></Invoice>")
        })
        {
            var changed = Encoding.UTF8.GetBytes(invoice.Replace(before, after));
            check(dated.Check(changed).SchemaConformant && Unbound(dated.CheckInvoice(changed, limits)),
                $"Structural validity cannot substitute for an exact, unique French invoice binding ({before})");
        }
        check(Unbound(dated.CheckCdar(bytes, limits)), "A matching French invoice descriptor cannot certify a CDAR message");

        // BR-FR-MAP-15 is exercised as an operator-supplied binding, without inferring
        // a DGFiP schema edition or claiming an official identifier-to-XSD mapping.
        const string baseId = "urn.cpro.gouv.fr:1p0:einvoicingextract#Base";
        const string fullId = "urn.cpro.gouv.fr:1p0:einvoicingextract#Full";
        foreach (var (selected, other) in new[] { (baseId, fullId), (fullId, baseId) })
        {
            var bound = Load(root, definition with { DocumentIdentifiers = [selected] }).WithAssessmentDate(First);
            byte[] Extract(string id) => Encoding.UTF8.GetBytes(invoice.Replace("urn:fixture:invoice", id));
            check(bound.CheckInvoice(Extract(selected), limits) is { Complete: true, SchemaConformant: true },
                $"BR-FR-MAP-15 accepts the exact extract identifier selected by the operator ({selected})");
            check(Unbound(bound.CheckInvoice(Extract(other), limits)),
                $"BR-FR-MAP-15 does not interchange BASE and FULL extract identifiers ({other})");
            check(Unbound(bound.CheckInvoice(Extract(selected.ToLowerInvariant()), limits)),
                $"BR-FR-MAP-15 does not case-fold an operator-selected extract identifier ({selected})");
        }

        var descriptor = JsonSerializer.SerializeToUtf8Bytes(definition);
        check(Rejected(() => FrenchExchangeSchemaValidator.Load(root, descriptor, Hash("wrong"u8.ToArray()))),
            "A trusted descriptor hash from different bytes is rejected");
        var duplicate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(descriptor)
            .Replace("\"Version\":", "\"Version\":\"other\",\"Version\":"));
        check(Rejected(() => FrenchExchangeSchemaValidator.Load(root, duplicate, Hash(duplicate))),
            "A hash-matched schema descriptor cannot contain duplicate nested authority fields");
        foreach (var (bad, reason) in new[]
        {
            (definition with { ValidFrom = Last, ValidThrough = First }, "inverted date interval"),
            (definition with { DocumentIdentifiers = [] }, "empty profile set"),
            (definition with { DocumentIdentifiers = ["invoice", "invoice"] }, "duplicate profile"),
            (definition with { ProcessIdentifiers = [" "] }, "blank process"),
            (definition with { ProcessIdentifiers = [new string('a', 1025)] }, "oversized process"),
            (definition with { RootName = "CreditNote" }, "undeclared root")
        })
            check(Rejected(() => Load(root, bad)), $"French schema descriptor rejects {reason}");

        const string source = "https://www.impots.gouv.fr/sites/default/files/media/1_metier/2_professionnel/EV/2_gestion/290_facturation_electronique/specification_externes_b2b/specifications-externes-v3.2.zip";
        foreach (var kind in new[] { "base-cii", "full-cii", "base-invoice", "full-invoice", "base-creditnote", "full-creditnote", "ereporting" })
        {
            var substitute = definition with
            {
                Manifest = definition.Manifest with { Version = "DGFiP-3.2-" + kind, Source = source },
                SourceArchiveSha256 = "cd8f6e817e37f329e6f62a35aa131b78a51379bec953445b774fa8adbaaa3862"
            };
            check(Rejected(() => Load(root, substitute)), $"DGFiP 3.2 {kind} rejects a substitute schema carrying the original archive identity");
        }

        File.AppendAllText(Path.Combine(root, definition.Entry), " ");
        check(Rejected(() => Load(root, definition)) && dated.CheckInvoice(bytes, limits).SchemaConformant,
            "An altered invoice XSD blocks reload without changing the existing verified schema snapshot");
    }

    private static void CheckReportingSelection(string root, Action<bool, string> check)
    {
        var definition = CreateDefinition(root, "Report", "",
            """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="Report" type="xs:integer"/></xs:schema>""");
        var valid = "<Report>1</Report>"u8.ToArray();
        var limits = new XmlInputLimits();
        var validator = Load(root, definition).WithAssessmentDate(Last);
        check(validator.CheckReporting(valid, limits) is { Complete: true, SchemaConformant: true },
            "A bound report schema accepts a valid report on its final day");
        check(validator.CheckReporting("<Report>bad</Report>"u8.ToArray(), limits) is { Complete: true, SchemaConformant: false },
            "Report content violating the selected XSD is distinguishable from unavailable schema evidence");
        check(Unbound(validator.CheckReporting("<Report xmlns='urn:other'>1</Report>"u8.ToArray(), limits)),
            "A matching report local name cannot substitute for the selected namespace");
        foreach (var restricted in new[]
        {
            definition with { DocumentIdentifiers = ["urn:report"] },
            definition with { ProcessIdentifiers = ["urn:process"] }
        })
            check(Unbound(Load(root, restricted).CheckReporting(valid, limits, First)),
                "Report schema selection preserves descriptor restrictions when identity is unavailable");
    }

    private static FrenchSchemaPackageDefinition CreateDefinition(string root, string name, string ns, string schema)
    {
        var entry = name + ".xsd";
        var bytes = Encoding.UTF8.GetBytes(schema);
        File.WriteAllBytes(Path.Combine(root, entry), bytes);
        var manifest = new RuleAssetManifest("fixture", "https://example.org/schema", "fixture", [new RuleAsset(entry, Hash(bytes))]);
        return new FrenchSchemaPackageDefinition(manifest, entry, name, ns, [], []) { ValidFrom = First, ValidThrough = Last };
    }

    private static FrenchExchangeSchemaValidator Load(string root, FrenchSchemaPackageDefinition definition)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(definition);
        return FrenchExchangeSchemaValidator.Load(root, bytes, Hash(bytes));
    }

    private static bool Unbound(FrenchSchemaCheckResult result) =>
        !result.Complete && !result.SchemaConformant && result.Issues.Any(issue => issue.Stage == "schema-selection");

    private static bool Rejected(Action load)
    {
        try { load(); }
        catch (InvalidDataException) { return true; }
        return false;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
