using EInvoice.SDK.Edifact;
using EInvoice.Validation;
using System.Security.Cryptography;
using System.Text;

namespace SmokeCases.Edifact;

internal static class DirectoryCases
{
    public static int Run(Action<bool, string> check)
    {
        // Invented table: it is not copied from a UN directory.
        const string table = """
            4.3.1  Segment table
            0010   UNH Header                                    M   1
            0020       ---- Segment group 1 -------------------- C   2---+
            0030   AAA First                                     M   1   |
            0040   BBB Second                                    C   1---+
            0050   UNT Trailer                                   M   1
            """;
        var root = EdifactDirectoryRules.ParseMessageTable(table);
        check(EdifactDirectoryRules.Matches(root, ["UNH", "AAA", "BBB", "AAA", "UNT"]), "Directory parser handles nested repeated groups");
        check(!EdifactDirectoryRules.Matches(root, ["UNH", "BBB", "UNT"]) && !EdifactDirectoryRules.Matches(root, ["UNH", "AAA", "AAA", "AAA", "UNT"]), "Directory parser checks group trigger and repetition");
        var malformedTableRejected = false;
        try { _ = EdifactDirectoryRules.ParseMessageTable(table.Replace("0030   AAA First                                     M   1   |", "0030   ??? Invalid table row", StringComparison.Ordinal)); }
        catch (InvalidDataException) { malformedTableRejected = true; }
        check(malformedTableRejected, "Directory reader rejects unrecognized positional rows instead of omitting them");
        const string definitions = """
            --------------------------------------------
                   TST  TEST SEGMENT
            010    C111 TEST COMPOSITE                         M    1
                   1234  Test code                             M      an..3
                   5678  Test number                           C      n..5
            020    1111 TEST VALUE                             C    1 an..7
            --------------------------------------------
            """;
        var segments = EdifactDirectoryRules.ParseSegments(definitions);
        check(segments.TryGetValue("TST", out var segment) && segment.Elements.Count == 2 && segment.Elements[0].Components[1].Representation == "n" && segment.Elements[0].Components[1].Length == 5,
            "Directory parser reads composite and simple element definitions");
        var findings = new List<Issue>();
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("TST", [new[] { "ABC", "12" }, new[] { "ok" }]), segment!, '.', new Dictionary<string, HashSet<string>>(), findings);
        check(findings.Count == 0, "Directory component validator accepts valid content");
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("TST", [new[] { "TOOLONG", "bad" }]), segment!, '.', new Dictionary<string, HashSet<string>>(), findings);
        check(findings.Any(x => x.Severity == "error"), "Directory component validator rejects excessive and nonnumeric values");
        // Synthetic element and composite directories exercise fallback without distributing directory data.
        const string elementDirectory = """
            --------------------------------------------
               1234  Example code
               Repr: an..3
            --------------------------------------------
               5678  Example number
               Repr: n..5
            --------------------------------------------
            """;
        const string compositeDirectory = """
            --------------------------------------------
               C111 TEST COMPOSITE
            010  1234  Example code      M  an..3
            020  5678  Example number    C  n..5
            --------------------------------------------
            """;
        const string segmentReference = """
            --------------------------------------------
               REF  TEST SEGMENT
            010  C111 TEST COMPOSITE    M  1
            020  1234 EXAMPLE CODE      C  1
            --------------------------------------------
            """;
        var dataElements = EdifactDirectoryRules.ParseDataElements(elementDirectory);
        var composites = EdifactDirectoryRules.ParseComposites(compositeDirectory);
        var referenced = EdifactDirectoryRules.ParseSegments(segmentReference, dataElements, composites);
        check(referenced.TryGetValue("REF", out var fallback) && fallback.Elements.Count == 2 && fallback.Elements[0].Components[1].Id == "5678" && fallback.Elements[1].Components[0].Length == 3 && fallback.DefinitionWarnings?.Count > 0,
            "Directory reader resolves element and composite references while reporting fallback");
        var fallbackIssues = new List<Issue>();
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ABC", "123456" }]), referenced["REF"], '.', new Dictionary<string, HashSet<string>>(), fallbackIssues);
        check(fallbackIssues.Any(x => x.Severity == "error"), "Referenced composite validates element representation");
        var qualifiedRule = new EdifactDirectoryRules.SegmentRule([new EdifactDirectoryRules.ElementRule(true,
            [new("1234", true, "an", 3, true), new("1131", false, "an", 3, true), new("3055", false, "an", 3, true)])]);
        var qualifiedCodes = new Dictionary<string, HashSet<string>> { ["1234"] = new(StringComparer.Ordinal) { "OK" } };
        var localFindings = new List<Issue>();
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ALT" }]), qualifiedRule, '.', qualifiedCodes, localFindings);
        var externalFindings = new List<Issue>();
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ALT", "L1", "9" }]), qualifiedRule, '.', qualifiedCodes, externalFindings);
        check(localFindings.Any(x => x.Severity == "error") && !externalFindings.Any(x => x.Severity == "error") && externalFindings.Any(x => x.Severity == "warning"),
            "Directory validation distinguishes unqualified and externally qualified codes");
        var externalPath = Path.Combine(Path.GetTempPath(), "einvoice-edifact-codes-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var bytes = Encoding.UTF8.GetBytes("{\"directory\":\"D96A\",\"elementId\":\"1234\",\"codeList\":\"L1\",\"agency\":\"9\",\"codes\":[\"ALT\"]}");
            File.WriteAllBytes(externalPath, bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var list = EdifactExternalCodeList.Load(externalPath, hash);
            var checkedExternal = new List<Issue>();
            EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ALT", "L1", "9" }]), qualifiedRule, '.', qualifiedCodes, checkedExternal, EdifactDirectory.D96A, null, [list]);
            check(checkedExternal.Count == 0, "Trusted external list checks the explicitly qualified value");
            var invalidExternal = new List<Issue>();
            EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "BAD", "L1", "9" }]), qualifiedRule, '.', qualifiedCodes, invalidExternal, EdifactDirectory.D96A, null, [list]);
            check(invalidExternal.Any(x => x.Severity == "error"), "Trusted external list rejects an absent value");
            var wrongIdentity = new List<Issue>();
            EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ALT", "L2", "9" }]), qualifiedRule, '.', qualifiedCodes, wrongIdentity, EdifactDirectory.D96A, null, [list]);
            check(wrongIdentity.Any(x => x.Severity == "warning"), "A different code-list identity remains unverified");
            var badHash = false;
            try { _ = EdifactExternalCodeList.Load(externalPath, new string('0', 64)); }
            catch (InvalidDataException) { badHash = true; }
            check(badHash, "External code-list bytes must match the trusted hash");
            var wrongScopeRule = new EdifactDirectoryRules.SegmentRule([new EdifactDirectoryRules.ElementRule(true,
                [new("1234", true, "an", 3, true), new("5678", false, "an", 3, true), new("1131", false, "an", 3, true), new("3055", false, "an", 3, true)])]);
            var scopeIssues = new List<Issue>();
            EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "ALT", "XYZ", "L1", "9" }]), wrongScopeRule, '.', qualifiedCodes, scopeIssues, EdifactDirectory.D96A, null, [list]);
            check(scopeIssues.Any(x => x.Severity == "error" && x.Message.Contains("1234", StringComparison.Ordinal)), "A later component's qualifiers do not select a list for an earlier code");
            var malformedBytes = Encoding.UTF8.GetBytes("{\"directory\":\"D96A\",\"directory\":\"D22A\",\"elementId\":\"1234\",\"codes\":[\"A\"]}");
            File.WriteAllBytes(externalPath, malformedBytes);
            var duplicateRejected = false;
            try { _ = EdifactExternalCodeList.Load(externalPath, Convert.ToHexString(SHA256.HashData(malformedBytes))); }
            catch (InvalidDataException) { duplicateRejected = true; }
            check(duplicateRejected, "External lists reject duplicate JSON identity fields even with a matching hash");
            var missingBytes = Encoding.UTF8.GetBytes("{\"directory\":\"D96A\",\"codes\":[\"A\"]}");
            File.WriteAllBytes(externalPath, missingBytes);
            var missingRejected = false;
            try { _ = EdifactExternalCodeList.Load(externalPath, Convert.ToHexString(SHA256.HashData(missingBytes))); }
            catch (InvalidDataException) { missingRejected = true; }
            check(missingRejected, "External lists reject missing element identity");
        }
        finally { File.Delete(externalPath); }
        var serviceIssues = new List<Issue>();
        EdifactServiceSyntax.Validate(new EdifactSegment("UNH", [new[] { "MESSAGE" }, new[] { "INVOIC", "D", "22A", "UN", "1234567" }]), '.', serviceIssues);
        check(serviceIssues.Any(x => x.Severity == "error"), "Service validation rejects an overlong message association code");
        var invalidService = new List<Issue>();
        EdifactServiceSyntax.Validate(new EdifactSegment("UNB", [new[] { "UNOC", "3" }, new[] { "SENDER" }, new[] { "RECEIVER" }, new[] { "261211", "1030" }, new[] { "I1" }, new[] { "", "AA" }]), '.', invalidService);
        check(invalidService.Any(x => x.Severity == "error"), "Service validation requires the password value when its composite is present");
        var validService = new List<Issue>();
        EdifactServiceSyntax.Validate(new EdifactSegment("UNH", [new[] { "M1" }, new[] { "ORDERS", "D", "96A", "UN" }, new[] { "COMMON" }, new[] { "1", "F" }]), '.', validService);
        check(validService.Count == 0, "Service validation accepts supported optional header fields");
        var numericService = new List<Issue>();
        EdifactServiceSyntax.Validate(new EdifactSegment("UNH", [new[] { "M1" }, new[] { "INVOIC", "D", "22A", "UN" }, new[] { "" }, new[] { "-1", "F" }]), '.', numericService);
        check(numericService.Any(x => x.Severity == "error"), "Service sequence numbers cannot use numeric signs or decimal marks");
        var extraService = new List<Issue>();
        EdifactServiceSyntax.Validate(new EdifactSegment("UNT", [new[] { "4" }, new[] { "M1" }, new[] { "EXTRA" }]), '.', extraService);
        check(extraService.Any(x => x.Severity == "error"), "Service validation rejects unexpected trailer elements");
        const string externalElement = "--------------------------------------------\n   1234  Example code\n   Note: Use ISO 4217.\n   Repr: an..3\n--------------------------------------------\n";
        var externalDefinitions = EdifactDirectoryRules.ParseDataElements(externalElement);
        var referenceFindings = new List<Issue>();
        EdifactDirectoryRules.ValidateSegment(new EdifactSegment("REF", [new[] { "AAA" }]), qualifiedRule, '.', new Dictionary<string, HashSet<string>>(), referenceFindings, EdifactDirectory.D96A, externalDefinitions, []);
        check(referenceFindings.Any(x => x.Severity == "warning" && x.Message.Contains("ISO 4217", StringComparison.Ordinal)), "External standard references are reported when no trusted list is available");
        const string codes = """
              1001  Document type
                    220 Order
                    380 Commercial invoice
            #|      381 Credit note
              1153  Reference
               ON Order number
               CT Contract number
              9991  Example code
            X  Z1 Marked for deletion
            """;
        var codeLists = EdifactDirectoryRules.ParseCodeLists(codes);
        check(codeLists["1001"].Contains("380") && codeLists["1001"].Contains("381") && !codeLists["1001"].Contains("ON") && codeLists["1153"].Contains("ON"), "Directory parser keeps code lists separate and reads D96A change markers");
        check(codeLists["9991"].Contains("Z1"), "Directory parser loads other code lists and retains codes marked for deletion");
        return 24;
    }
}
