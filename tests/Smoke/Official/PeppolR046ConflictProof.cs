// Checks the pinned Peppol R046 source and evidence of a rule conflict.

using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

// A rule-specific proof, not a valid invoice: R046's only active context uses
// an endpoint scheme excluded by the simultaneously bound CEN/Peppol lists.
internal static class PeppolR046ConflictProof
{
    private const string CenHash = "268d4f7a2688676695e6c69cba6fba69a6802604fee12cb544a6b30ff09555a3";
    private const string PeppolHash = "f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148";
    private static readonly XNamespace Sch = "http://purl.oclc.org/dsdl/schematron";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static XDocument Load(string filename, string expected)
    {
        var data = File.ReadAllBytes(Path.Combine("var", "discovery", "peppol-rules", filename));
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("R046 source fingerprint mismatch");
        using var input = new MemoryStream(data, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }
    internal static object? Observe(byte[] xml, string hash, ProfileIdentity identity, Result result, PositiveRuleTrace trace)
    {
        if (identity.Syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) || identity.SpecificationId != "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0" || !result.Complete || result.IsValid)
            return null;
        if (result.Issues.Any(i => i.Stage == "schematron" && i.Rule == "PEPPOL-COMMON-R046"))
            return null;
        var errors = result.Issues.Where(i => i.Severity == "error").ToArray();
        if (errors.Length != 2 || !errors.Any(i => i.Stage == "schematron" && i.Rule == "BR-CL-25") || !errors.Any(i => i.Stage == "schematron" && i.Rule == "PEPPOL-EN16931-CL008"))
            return null;
        using var input = new MemoryStream(xml, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var endpoints = XDocument.Load(reader).Descendants(Cbc + "EndpointID").Where(x => (string?)x.Attribute("schemeID") == "9907").ToArray();
        if (endpoints.Length != 1)
            return null;
        var cen = Load("CEN-EN16931-UBL.sch", CenHash);
        var peppol = Load("PEPPOL-EN16931-UBL.sch", PeppolHash);
        var assertion = peppol.Descendants(Sch + "assert").Single(x => (string?)x.Attribute("id") == "PEPPOL-COMMON-R046");
        if ((string?)assertion.Parent?.Attribute("context") != "cbc:EndpointID[@schemeID = '9907']" || (string?)assertion.Attribute("test") != "u:checkCF(normalize-space())")
            return null;
        var codelist = cen.Descendants(Sch + "assert").Single(x => (string?)x.Attribute("id") == "BR-CL-25");
        string test = (string?)codelist.Attribute("test") ?? "";
        int start = test.IndexOf("contains(' ", StringComparison.Ordinal);
        if (start < 0)
            return null;
        start += "contains(' ".Length;
        int end = test.IndexOf(" '", start, StringComparison.Ordinal);
        if (end < 0)
            return null;
        if (test[start..end].Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("9907", StringComparer.Ordinal))
            return null;
        object? fired = trace.Find(xml, hash, identity, "PEPPOL-COMMON-R046");
        if (fired is null)
            return null;
        return new
        {
            kind = "source-and-runtime-context-conflict",
            documentSha256 = hash,
            cenSourceSha256 = CenHash,
            peppolSourceSha256 = PeppolHash,
            scheme = "9907",
            sourceContext = "cbc:EndpointID[@schemeID = '9907']",
            runtimeTrace = fired,
            expectedErrors = new[] { "BR-CL-25", "PEPPOL-EN16931-CL008" },
            isValid = false
        };
    }
}
