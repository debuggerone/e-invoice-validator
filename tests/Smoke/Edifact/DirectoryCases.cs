using EInvoice.SDK.Edifact;
using EInvoice.Validation;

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
        const string codes = """
              1001  Document type
                    220 Order
                    380 Commercial invoice
            #|      381 Credit note
              1153  Reference
               ON Order number
               CT Contract number
            """;
        var codeLists = EdifactDirectoryRules.ParseCodeLists(codes);
        check(codeLists["1001"].Contains("380") && codeLists["1001"].Contains("381") && !codeLists["1001"].Contains("ON") && codeLists["1153"].Contains("ON"), "Directory parser keeps code lists separate and reads D96A change markers");
        return 6;
    }
}
