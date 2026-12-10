// Checks fingerprinted FeRD assets and evidence for the date format 205 conflict.

using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

// Validates the selected EXTENDED date-context conflict. The document remains
// invalid; the 205 assertion must fire and the original format rule must fail.
internal static class FerdDate205ConflictProof
{
    const string Runtime = "52b44e77be20de05ee090eec0c4bbe69df239b608aefcaca2e24ffb1a0e50a6e";
    const string CodeDb = "6e23aedbba0e3b32b3b1211d145186193215f56f755201555306c42327e75fbc";
    static readonly XNamespace Xsl = "http://www.w3.org/1999/XSL/Transform", Svrl = "http://purl.oclc.org/dsdl/svrl", Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    static XDocument Load(JsonElement assets, string root, string hash)
    {
        var matches = assets.EnumerateObject().Select(x => x.Value).Where(x => x.GetProperty("sha256").GetString() == hash).ToArray();
        if (matches.Length == 0)
            throw new InvalidDataException("Missing 205 proof asset");
        root = Path.GetFullPath(root);
        string path = Path.GetFullPath(Path.Combine(root, matches[0].GetProperty("path").GetString()!));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Invalid proof asset path");
        byte[] bytes = File.ReadAllBytes(path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("205 proof asset hash mismatch");
        using var input = new MemoryStream(bytes, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }
    internal static object? Observe(byte[] xml, string hash, ProfileIdentity identity, Result result, PositiveRuleTrace trace, string packageRoot)
    {
        if (identity.Syntax != InvoiceSyntax.CrossIndustryInvoice || identity.SpecificationId != "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended" || !result.Complete || result.IsValid)
            return null;
        if (result.Issues.Any(i => i.Rule == "BR-FXEXT-CII-DT-097a"))
            return null;
        var errors = result.Issues.Where(i => i.Severity == "error").ToArray();
        if (errors.Length != 1 || errors[0].Stage != "schematron" || errors[0].Rule != "FX-SCH-A-000786")
            return null;
        using var input = new MemoryStream(xml, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var times = XDocument.Load(reader).Descendants(Udt + "DateTimeString").Where(t => (string?)t.Attribute("format") == "205").ToArray();
        if (times.Length != 1 || times[0].Value.Length != 12 || !times[0].Value.All(char.IsAsciiDigit))
            return null;
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "manifest.json")));
        var assets = manifest.RootElement.GetProperty("artifacts");
        var sheet = Load(assets, packageRoot, Runtime);
        var codes = Load(assets, packageRoot, CodeDb);
        var rules = sheet.Descendants(Svrl + "failed-assert").Where(a => ((string?)a.Attribute("id") ?? a.Elements(Xsl + "attribute").FirstOrDefault(n => (string?)n.Attribute("name") == "id")?.Value) == "BR-FXEXT-CII-DT-097a").ToArray();
        if (rules.Length != 1 || !((string?)rules[0].Attribute("test") ?? "").Contains("[0-5][0-9]", StringComparison.Ordinal) || (string?)rules[0].Ancestors(Xsl + "template").FirstOrDefault()?.Attribute("match") != "//udt:DateTimeString[@format = '205']")
            return null;
        var list = codes.Descendants().SingleOrDefault(e => e.Name.LocalName == "cl" && (string?)e.Attribute("id") == "3");
        if (list is null || list.Descendants().Any(e => e.Name.LocalName == "enumeration" && (string?)e.Attribute("value") == "205"))
            return null;
        object? fired = trace.Find(xml, hash, identity, "BR-FXEXT-CII-DT-097a");
        if (fired is null)
            return null;
        return new
        {
            kind = "source-and-runtime-context-conflict",
            documentSha256 = hash,
            stylesheetSha256 = Runtime,
            codeListSha256 = CodeDb,
            format = "205",
            sourceDigits = 12,
            conflictingRule = "FX-SCH-A-000786",
            runtimeTrace = fired,
            isValid = false
        };
    }
}
