// Synthetic cases for French package trust, schema selection and tax-list ambiguity.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchPackageEvidenceCases
{
    internal static void Run(Action<bool, string> check)
    {
        var root = Directory.CreateDirectory(Path.Combine("var", "tests", "fr-evidence-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var xsd = Encoding.UTF8.GetBytes("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"Report\" type=\"xs:string\"/></xs:schema>");
            File.WriteAllBytes(Path.Combine(root, "schema.xsd"), xsd);
            var manifest = new RuleAssetManifest("fixture", "https://example.org/schema", "fixture", [new RuleAsset("schema.xsd", Hash(xsd))]);
            var direct = new FrenchExchangeSchemaValidator(root, manifest, "schema.xsd", "Report", "");
            var report = Encoding.UTF8.GetBytes("<Report>ok</Report>");
            check(direct.Check(report).SchemaConformant && !direct.CheckReporting(report, new XmlInputLimits()).Complete,
                "Reporting schema selection requires an authenticated descriptor");
            var definition = new FrenchSchemaPackageDefinition(manifest, "schema.xsd", "Report", "", [], []) { SourceArchiveSha256 = new string('A', 64) };
            var descriptor = JsonSerializer.SerializeToUtf8Bytes(definition);
            var selected = FrenchExchangeSchemaValidator.Load(root, descriptor, Hash(descriptor));
            var explicitSelectionRejected = false;
            try { selected.WithExplicitDgfipSchemaSelection(); }
            catch (InvalidOperationException) { explicitSelectionRejected = true; }
            check(explicitSelectionRejected, "Explicit DGFiP schema selection rejects unrelated authenticated descriptors");
            check(selected.SourceArchiveSha256 == new string('a', 64) && selected.CheckReporting(report, new XmlInputLimits()).Complete,
                "Authenticated reporting descriptor can select its schema");
            var invalidDescriptor = JsonSerializer.SerializeToUtf8Bytes(definition with { SourceArchiveSha256 = "invalid" });
            var invalidRejected = false;
            try { _ = FrenchExchangeSchemaValidator.Load(root, invalidDescriptor, Hash(invalidDescriptor)); }
            catch (InvalidDataException) { invalidRejected = true; }
            check(invalidRejected, "Schema descriptor rejects an invalid source archive identity");

            var xsl = Encoding.UTF8.GetBytes("<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"/></xsl:stylesheet>");
            File.WriteAllBytes(Path.Combine(root, "rules.xsl"), xsl);
            object Asset(string path, byte[] data) => new { path, sha256 = Hash(data), source = "https://example.org/fixture", license = "fixture", distribution = "download" };
            var packageBytes = JsonSerializer.SerializeToUtf8Bytes(new {
                schemaVersion = 1, standard = "france-invoice", version = "future-fixture",
                artifacts = new Dictionary<string, object> { ["schema"] = Asset("schema.xsd", xsd), ["rules"] = Asset("rules.xsl", xsl) },
                profiles = new { fixture = new { syntax = "CrossIndustryInvoice", documentIdentifiers = new[] { "urn:fixture" }, steps = new[] {
                    new { id = "schema", type = "xsd", artifact = "schema", resultFormat = "schema-diagnostics", onFailure = "stop" },
                    new { id = "rules", type = "xslt", artifact = "rules", resultFormat = "svrl", onFailure = "continue" } } } }
            });
            File.WriteAllBytes(Path.Combine(root, "manifest.json"), packageBytes);
            bool Rejects(Action action) { try { action(); return false; } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return true; } }
            check(Rejects(() => PortableRulePackage.LoadWithIdentity(root)), "Unknown French package versions cannot bypass manifest trust");
            check(Rejects(() => PortableRulePackage.LoadWithTrustedManifestHash(root, new string('0', 64))), "French package rejects wrong manifest identity");
            check(PortableRulePackage.LoadWithTrustedManifestHash(root, Hash(packageBytes)).IsAuthenticatedSnapshot,
                "A caller-authenticated French fixture captures its package identity");
            var duplicate = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(packageBytes).Replace("\"license\":\"fixture\"", "\"license\":\"fixture\",\"license\":\"fixture\""));
            File.WriteAllBytes(Path.Combine(root, "manifest.json"), duplicate);
            check(Rejects(() => PortableRulePackage.LoadWithTrustedManifestHash(root, Hash(duplicate))), "French package rejects duplicate nested manifest properties");
            File.WriteAllBytes(Path.Combine(root, "manifest.json"), packageBytes);
            File.AppendAllText(Path.Combine(root, "rules.xsl"), " ");
            check(Rejects(() => PortableRulePackage.LoadWithTrustedManifestHash(root, Hash(packageBytes))), "Authenticated French package rejects modified assets");
            File.Delete(Path.Combine(root, "rules.xsl"));
            check(Rejects(() => PortableRulePackage.LoadWithTrustedManifestHash(root, Hash(packageBytes))), "Authenticated French package rejects missing assets");

            var listBytes = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"vatCategory":["S"],"taxType":["VAT","GST"],"currency":["EUR"]}}""");
            var lists = French15CodeLists.Load(listBytes, Hash(listBytes));
            var cii = "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><rsm:SupplyChainTradeTransaction><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>BAD</ram:InvoiceCurrencyCode><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:TypeCode>GST</ram:TypeCode><ram:CategoryCode>BAD</ram:CategoryCode></ram:ApplicableTradeTax></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
            var ubl = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:DocumentCurrencyCode>BAD</cbc:DocumentCurrencyCode><cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:ID>BAD</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme><cac:TaxScheme><cbc:ID>GST</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>";
            foreach (var xml in new[] { cii, ubl })
            {
                var result = French15CodeListChecks.Check(Encoding.UTF8.GetBytes(xml), lists);
                check(!result.Complete && !result.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-vatCategory") &&
                    result.Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-currency"),
                    "Conflicting tax types leave VAT membership incomplete but retain independent errors");
            }
            var ciiVat = cii.Replace("<ram:TypeCode>GST</ram:TypeCode>", "");
            var ublVat = ubl.Replace("<cac:TaxScheme><cbc:ID>GST</cbc:ID></cac:TaxScheme>", "");
            foreach (var xml in new[] { ciiVat, ublVat })
                check(French15CodeListChecks.Check(Encoding.UTF8.GetBytes(xml), lists).Issues.Any(i => i.Rule == "AFNOR-1.5-CODE-vatCategory"),
                    "An unambiguous VAT category is checked against its trusted list");
        }
        finally { Directory.Delete(root, true); }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
