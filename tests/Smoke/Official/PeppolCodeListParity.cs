// Verifies pinned Peppol code lists and compares their validation behavior.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class PeppolCodeListParity
{
    internal static void Run(string packageRoot, string listsRoot)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        var lockPath = Path.Combine("resources", "validation-rules", "resources", "validation-rules", "peppol", "3.0.22", "codelists.lock.json");
        using var codeLock = JsonDocument.Parse(File.ReadAllText(lockPath));
        XNamespace cl = "urn:fdc:difi.no:2017:vefa:structure:CodeList-1";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        var cases = new[]{
   (list:"ISO4217_2015.xml",rule:"BR-CL-04",kind:"currency"),
   (list:"ISO3166-1_Alpha2.xml",rule:"BR-CL-14",kind:"country"),
   (list:"UNECERec20-11e.xml",rule:"BR-CL-23",kind:"unit")
  };
        var seeds = new[] { ("invoice", "positive-BIS3_Invoice_positive.xml"), ("creditnote", "positive-ubl-tc434-creditnote1.xml") };
        var results = new List<object>();
        int failed = 0;
        foreach (var item in cases)
        {
            var suffix = "structure/codelist/" + item.list;
            var pinned = codeLock.RootElement.GetProperty("files").EnumerateArray().Single(x => x.GetProperty("path").GetString() == suffix);
            var data = File.ReadAllBytes(Path.Combine(listsRoot, "structure", "codelist", item.list));
            var hash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            if (hash != pinned.GetProperty("sha256").GetString())
                throw new InvalidDataException("Code-list hash mismatch: " + suffix);
            var values = XDocument.Parse(System.Text.Encoding.UTF8.GetString(data)).Descendants(cl + "Code").Select(e => (string?)e.Element(cl + "Id")).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToHashSet(StringComparer.Ordinal);
            if (values.Count == 0)
                throw new InvalidDataException("Empty code list: " + suffix);
            var invalid = "ZZZ_INVALID";
            if (values.Contains(invalid))
                throw new InvalidDataException("Invalid sentinel occurs in code list");
            foreach (var (syntax, file) in seeds)
            {
                var seed = Path.Combine("tests", "Conformance", "generated", "peppol-bis-billing", file);
                foreach (var expectReject in new[] { false, true })
                {
                    var xml = XDocument.Load(seed, LoadOptions.PreserveWhitespace);
                    XElement element = item.kind switch
                    {
                        "currency" => xml.Root?.Element(cbc + "DocumentCurrencyCode")!,
                        "country" => xml.Descendants(cac + "AccountingSupplierParty").First().Descendants(cac + "Country").First().Element(cbc + "IdentificationCode")!,
                        "unit" => xml.Descendants(cac + (syntax == "invoice" ? "InvoiceLine" : "CreditNoteLine")).First().Element(cbc + (syntax == "invoice" ? "InvoicedQuantity" : "CreditedQuantity"))!,
                        _ => throw new InvalidDataException("Unknown code field")
                    };
                    if (element is null)
                        throw new InvalidDataException("Missing candidate code field: " + item.kind + "/" + syntax);
                    var original = item.kind == "unit" ? (string?)element.Attribute("unitCode") : element.Value;
                    var valid = original is not null && values.Contains(original) ? original : values.Order(StringComparer.Ordinal).First();
                    var candidate = expectReject ? invalid : valid;
                    if (item.kind == "unit")
                        element.SetAttributeValue("unitCode", candidate);
                    else
                        element.Value = candidate;
                    var bytes = System.Text.Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
                    var actual = registry.Validate(bytes, "3.0.22", validator);
                    var observed = actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == item.rule && i.Severity == "error");
                    var matched = actual.Complete && observed == expectReject;
                    if (!matched)
                        failed++;
                    results.Add(new
                    {
                        syntax,
                        list = suffix,
                        listSha256 = hash,
                        rule = item.rule,
                        expectReject,
                        fixtureSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                        actualComplete = actual.Complete,
                        observed,
                        matched,
                        issues = actual.Issues
                    });
                    Console.WriteLine($"{(matched ? "PASS" : "FAIL")} Peppol code list {syntax}/{item.rule} reject={expectReject}");
                }
            }
        }
        // Verify the exact known 3.0.22 source discrepancy at the rule boundary.
        // ISO XML and Schematron remain independently pinned; neither is rewritten.
        var discrepancyPath = Path.Combine("resources", "peppol-3.0.22-currency-discrepancy.json");
        using (var discrepancy = JsonDocument.Parse(File.ReadAllText(discrepancyPath)))
        using (var sourceLock = JsonDocument.Parse(File.ReadAllText(Path.Combine("resources", "validation-rules", "resources", "validation-rules", "peppol", "3.0.22", "source-lock.json"))))
        {
            var pin = discrepancy.RootElement;
            var expectedList = pin.GetProperty("currencyList");
            var expectedRule = pin.GetProperty("ruleSource");
            var rulePin = sourceLock.RootElement.GetProperty("files").EnumerateArray().Single(x => x.GetProperty("path").GetString() == expectedRule.GetProperty("path").GetString());
            var listPin = codeLock.RootElement.GetProperty("files").EnumerateArray().Single(x => x.GetProperty("path").GetString() == expectedList.GetProperty("path").GetString());
            var missing = pin.GetProperty("expectedDifference").GetProperty("missingFromRule").EnumerateArray().Select(x => x.GetString()).ToArray();
            var extra = pin.GetProperty("expectedDifference").GetProperty("extraInRule").EnumerateArray().Select(x => x.GetString()).ToArray();
            var pinnedRules = pin.GetProperty("rules").EnumerateArray().Select(x => x.GetString()).ToArray();
            if (pin.GetProperty("release").GetString() != "3.0.22" || sourceLock.RootElement.GetProperty("version").GetString() != "3.0.22" ||
               pin.GetProperty("commit").GetString() != sourceLock.RootElement.GetProperty("commit").GetString() ||
               pin.GetProperty("commit").GetString() != codeLock.RootElement.GetProperty("commit").GetString() ||
               expectedList.GetProperty("sha256").GetString() != listPin.GetProperty("sha256").GetString() ||
               expectedRule.GetProperty("sha256").GetString() != rulePin.GetProperty("sha256").GetString() ||
               !missing.SequenceEqual(new[] { "STN" }) || !extra.SequenceEqual(new[] { "STD" }) ||
               !pinnedRules.SequenceEqual(new[] { "BR-CL-03", "BR-CL-04", "BR-CL-05" }))
                throw new InvalidDataException("Invalid release-specific currency discrepancy pin.");
            var listPath = Path.Combine(listsRoot, "structure", "codelist", "ISO4217_2015.xml");
            var listBytes = File.ReadAllBytes(listPath);
            var listHash = Convert.ToHexString(SHA256.HashData(listBytes)).ToLowerInvariant();
            if (listHash != expectedList.GetProperty("sha256").GetString())
                throw new InvalidDataException("Currency source hash mismatch.");
            var listed = XDocument.Parse(System.Text.Encoding.UTF8.GetString(listBytes)).Descendants(cl + "Code").Select(x => (string?)x.Element(cl + "Id")).ToHashSet(StringComparer.Ordinal);
            if (!listed.Contains("STN") || listed.Contains("STD"))
                throw new InvalidDataException("Pinned currency list does not contain the expected discrepancy.");
            foreach (var (syntax, file) in seeds)
                foreach (var rule in new[] { "BR-CL-03", "BR-CL-04", "BR-CL-05" })
                    foreach (var code in new[] { "STN", "STD" })
                    {
                        var xml = XDocument.Load(Path.Combine("tests", "Conformance", "generated", "peppol-bis-billing", file), LoadOptions.PreserveWhitespace);
                        var root = xml.Root ?? throw new InvalidDataException("Missing invoice root.");
                        if (rule == "BR-CL-03")
                            (root.Element(cac + "LegalMonetaryTotal")?.Element(cbc + "PayableAmount") ?? throw new InvalidDataException("Missing payable amount.")).SetAttributeValue("currencyID", code);
                        else if (rule == "BR-CL-04")
                            (root.Element(cbc + "DocumentCurrencyCode") ?? throw new InvalidDataException("Missing document currency.")).Value = code;
                        else
                        {
                            var taxCurrency = root.Element(cbc + "TaxCurrencyCode");
                            if (taxCurrency is null)
                            {
                                taxCurrency = new XElement(cbc + "TaxCurrencyCode");
                                (root.Element(cbc + "DocumentCurrencyCode") ?? throw new InvalidDataException("Missing document currency.")).AddAfterSelf(taxCurrency);
                            }
                            taxCurrency.Value = code;
                        }
                        var bytes = System.Text.Encoding.UTF8.GetBytes(xml.ToString(SaveOptions.DisableFormatting));
                        var actual = registry.Validate(bytes, "3.0.22", validator);
                        var observed = actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == rule && i.Severity == "error");
                        var expectedReject = code == "STN";
                        var matched = actual.Complete && observed == expectedReject;
                        if (!matched)
                            failed++;
                        results.Add(new
                        {
                            syntax,
                            rule,
                            code,
                            listSha256 = listHash,
                            ruleSourceSha256 = expectedRule.GetProperty("sha256").GetString(),
                            expectedReject,
                            fixtureSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                            actualComplete = actual.Complete,
                            observed,
                            matched,
                            issues = actual.Issues
                        });
                        Console.WriteLine($"{(matched ? "PASS" : "FAIL")} Peppol currency discrepancy {syntax}/{rule}/{code}");
                    }
        }
        var staticRoot = Path.Combine("tests", "Conformance", "generated", "peppol-bis-billing", "codelist-static");
        using (var staticManifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(staticRoot, "manifest.json"))))
        {
            foreach (var item in staticManifest.RootElement.GetProperty("cases").EnumerateArray())
            {
                var file = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing static fixture");
                if (Path.GetFileName(file) != file || !file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsafe static fixture path");
                var bytes = File.ReadAllBytes(Path.Combine(staticRoot, file));
                var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (item.GetProperty("sha256").GetString() != hash)
                    throw new InvalidDataException("Static code fixture hash mismatch: " + file);
                var list = item.GetProperty("listPath").GetString() ?? throw new InvalidDataException("Missing list path");
                var pinned = codeLock.RootElement.GetProperty("files").EnumerateArray().Single(x => x.GetProperty("path").GetString() == list);
                if (item.GetProperty("listSha256").GetString() != pinned.GetProperty("sha256").GetString())
                    throw new InvalidDataException("Static fixture list lock mismatch: " + file);
                var listFile = Path.Combine(listsRoot, list.Replace('/', Path.DirectorySeparatorChar));
                var listHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(listFile))).ToLowerInvariant();
                if (listHash != pinned.GetProperty("sha256").GetString())
                    throw new InvalidDataException("Static fixture list bytes mismatch: " + file);
                var rule = item.GetProperty("expectedRule").GetString();
                var outcome = item.GetProperty("expectedRuleOutcome").GetString();
                if (string.IsNullOrWhiteSpace(rule) || outcome is not ("success" or "error"))
                    throw new InvalidDataException("Invalid static rule expectation");
                var severity = item.TryGetProperty("expectedSeverity", out var sev) && sev.ValueKind == JsonValueKind.String ? sev.GetString() : null;
                if (outcome == "error" && string.IsNullOrEmpty(severity))
                    throw new InvalidDataException("Missing static severity");
                var actual = registry.Validate(bytes, "3.0.22", validator);
                var found = actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == rule);
                var matched = actual.Complete && (outcome == "success" ? !found : actual.Issues.Any(i => i.Stage == "schematron" && i.Rule == rule && i.Severity == severity));
                if (!matched)
                    failed++;
                results.Add(new
                {
                    fixture = file,
                    fixtureSha256 = hash,
                    list,
                    listSha256 = listHash,
                    rule,
                    outcome,
                    severity,
                    actualComplete = actual.Complete,
                    matched,
                    issues = actual.Issues
                });
                Console.WriteLine($"{(matched ? "PASS" : "FAIL")} Peppol static code-list {file} {rule} {outcome}");
            }
        }
        var report = Environment.GetEnvironmentVariable("PEPPOL_CODE_PARITY_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        if (failed != 0)
            throw new InvalidDataException($"Peppol code-list candidate mismatches: {failed}/{results.Count}");
    }
}
