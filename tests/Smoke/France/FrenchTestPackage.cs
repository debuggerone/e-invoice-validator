// Synthetic authenticated packages for exercising independent supplements.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchTestPackage
{
    internal static LoadedRulePackage Create(bool cdar = false, Action<bool, string>? check = null)
    {
        var root = Directory.CreateDirectory(Path.Combine("var", "tests", "french-test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var ns = cdar ? "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" : "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            var name = cdar ? "CrossDomainAcknowledgementAndResponse" : "CrossIndustryInvoice";
            File.WriteAllText(Path.Combine(root, "schema.xsd"), $"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{ns}\"><xs:element name=\"{name}\" type=\"xs:string\"/></xs:schema>");
            const string xsl = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:svrl=\"http://purl.oclc.org/dsdl/svrl\"><xsl:template match=\"/\"><svrl:schematron-output/></xsl:template></xsl:stylesheet>";
            File.WriteAllText(Path.Combine(root, "base.xsl"), xsl);
            File.WriteAllText(Path.Combine(root, "french.xsl"), xsl);
            object Asset(string path) => new { path, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, path)))).ToLowerInvariant(), source = "https://example.org/test", license = "Test fixture", distribution = "download" };
            var artifacts = new Dictionary<string, object> { ["schema"] = Asset("schema.xsd"), ["base"] = Asset("base.xsl"), ["french"] = Asset("french.xsl") };
            var steps = new List<object> { new { id = "xsd", type = "xsd", artifact = "schema", resultFormat = "schema-diagnostics", onFailure = "stop" }, new { id = "base", type = "xslt", artifact = "base", resultFormat = "svrl", onFailure = "continue" } };
            if (!cdar) steps.Add(new { id = "french", type = "xslt", artifact = "french", resultFormat = "svrl", onFailure = "continue" });
            var profile = new { syntax = name, documentIdentifiers = new[] { cdar ? "urn.cpro.gouv.fr:1p0:CDV:invoice" : "urn:cen.eu:en16931:2017" }, steps };
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, standard = cdar ? "france-cdar" : "france-invoice", version = "1.4.0.04", artifacts, profiles = new Dictionary<string, object> { ["fixture"] = profile } });
            File.WriteAllBytes(Path.Combine(root, "manifest.json"), manifest);
            var digest = Convert.ToHexString(SHA256.HashData(manifest));
            var package = PortableRulePackage.LoadWithTrustedManifestHash(root, digest);
            if (check is not null)
            {
                check(package.IsAuthenticatedSnapshot && !(package with { Standard = "other" }).IsAuthenticatedSnapshot,
                    "French package authentication is bound to the captured identity");
                var unsignedRejected = false;
                try { _ = PortableRulePackage.LoadWithIdentity(root); }
                catch (InvalidDataException) { unsignedRejected = true; }
                check(unsignedRejected, "Historical French package rejects missing trust");
                using var key = RSA.Create(2048);
                var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
                check(PortableRulePackage.LoadSignedWithIdentity(root, key, signature).IsAuthenticatedSnapshot,
                    "Historical French package accepts a verified detached signature");
                File.AppendAllText(Path.Combine(root, "base.xsl"), " ");
                var modifiedRejected = false;
                try { _ = PortableRulePackage.LoadWithTrustedManifestHash(root, digest); }
                catch (InvalidDataException) { modifiedRejected = true; }
                check(modifiedRejected, "Historical French package rejects modified rule assets");
            }
            return package;
        }
        finally { Directory.Delete(root, true); }
    }
}
