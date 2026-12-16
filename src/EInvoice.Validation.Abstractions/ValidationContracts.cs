using System.Xml.Linq;

namespace EInvoice.Validation;

public record Issue(string Stage, string Severity, string Message, string? Rule = null)
{
    /// <summary>Recognized SVRL flag before any profile-specific level override.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? OriginalSeverity { get; init; }

    public int? Line
    {
        get; init;
    }
    public int? Column
    {
        get; init;
    }
    public string? Location
    {
        get; init;
    }
    public string? Test
    {
        get; init;
    }
    public int? StylesheetIndex
    {
        get; init;
    }
}
public record Result(IReadOnlyList<Issue> Issues, bool Complete)
{
    public bool IsValid => Complete && !Issues.Any(x => x.Severity is not ("warning" or "information"));
    /// <summary>Set when XML or schema checks conclusively reject input before business rules run.</summary>
    public bool RejectedDuringSchema { get; init; }
    /// <summary>Optional complete, operation-specific worker result.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? SupplementaryResult { get; init; }
    /// <summary>Declared profile selected by the registry, when profile detection succeeds.</summary>
    public ProfileIdentity? Profile { get; init; }
    /// <summary>Distinguishes a rejected document from an inconclusive technical failure.</summary>
    public string Outcome => RejectedDuringSchema ? "rejected" : !Complete ? "incomplete" : IsValid ? "valid" : "rejected";
}
public interface ISchematron
{
    XDocument Evaluate(byte[] xml, string trustedStylesheet);
}
public interface IVerifiedSchematron : ISchematron
{
    XDocument Evaluate(byte[] xml, string trustedStylesheet, IReadOnlyDictionary<string, string> verifiedAssets);
}
/// <summary>Executes exclusively from supplied verified bytes, including all transitive resources. Implementations must not reopen paths or access undeclared resources.</summary>
public interface ISnapshotSchematron : ISchematron
{
    XDocument EvaluateSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets);
}
/// <summary>Limits diagnostics retained in a validation result; exceeding a limit makes the result incomplete.</summary>
public sealed record DiagnosticLimits(int MaxCount = 1000, int MaxFieldCharacters = 16384, int MaxTotalCharacters = 1000000);
