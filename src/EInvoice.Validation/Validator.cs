// Validates invoices and collects bounded diagnostics.

using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
namespace EInvoice.Validation;

public record Issue(string Stage, string Severity, string Message, string? Rule = null)
{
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
public sealed class Validator
{
    private readonly ISchematron schematron;
    private readonly DiagnosticLimits diagnosticLimits;
    /// <summary>The XML resource limits applied by this validator.</summary>
    public XmlInputLimits InputLimits { get; }
    public Validator(ISchematron schematron) : this(schematron, null) { }
    public Validator(ISchematron schematron, DiagnosticLimits? diagnosticLimits) : this(schematron, diagnosticLimits, new XmlInputLimits()) { }
    /// <summary>Creates a validator with explicit bounded XML input limits.</summary>
    public Validator(ISchematron schematron, DiagnosticLimits? diagnosticLimits, XmlInputLimits inputLimits)
    {
        ArgumentNullException.ThrowIfNull(schematron);
        ArgumentNullException.ThrowIfNull(inputLimits);
        inputLimits.Validate();
        InputLimits = inputLimits;
        this.schematron = schematron;
        this.diagnosticLimits = diagnosticLimits ?? new();
        if (this.diagnosticLimits.MaxCount < 1 || this.diagnosticLimits.MaxCount > 1000 || this.diagnosticLimits.MaxFieldCharacters < 1 || this.diagnosticLimits.MaxFieldCharacters > 16384 || this.diagnosticLimits.MaxTotalCharacters < 1 || this.diagnosticLimits.MaxTotalCharacters > 1000000)
            throw new ArgumentOutOfRangeException(nameof(diagnosticLimits), "Diagnostic limits must be positive and no greater than the supported hard limits.");
    }
    // Bound diagnostic accumulation as well as input size: a small invalid document can
    // otherwise produce an exceptionally large number of schema or rule messages.
    private sealed class DiagnosticLimitException : Exception
    {
    }
    private struct TemporalSuffix
    {
        private char a, b, c, d, e, f, sa, sb, sc, sd, se, sf;
        private int length, savedLength;
        public void Append(string value)
        {
            foreach (char ch in value)
            {
                a = b;
                b = c;
                c = d;
                d = e;
                e = f;
                f = ch;
                if (length < 6)
                    length++;
                if (!char.IsWhiteSpace(ch))
                {
                    sa = a;
                    sb = b;
                    sc = c;
                    sd = d;
                    se = e;
                    sf = f;
                    savedLength = length;
                }
            }
        }
        public bool InvalidOffset()
        {
            if (savedLength < 6 || sa is not ('+' or '-') || sd != ':' || sb is < '0' or > '9' || sc is < '0' or > '9' || se is < '0' or > '9' || sf is < '0' or > '9')
                return false;
            int hours = (sb - '0') * 10 + sc - '0', minutes = (se - '0') * 10 + sf - '0';
            return hours > 14 || minutes > 59 || (hours == 14 && minutes != 0);
        }
    }
    public Result Validate(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets) => Validate(xml, schemas, stylesheets, null);
    public Result Validate(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets, IReadOnlyDictionary<string, string>? severityOverrides) =>
     Validate(xml, schemas, stylesheets, severityOverrides, null);
    public Result Validate(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets, IReadOnlyDictionary<string, string>? severityOverrides, IReadOnlyList<IReadOnlyDictionary<string, string>>? stylesheetAssets = null)
    {
        return ValidateSnapshot(xml, schemas, stylesheets, severityOverrides, stylesheetAssets, null);
    }
    internal Result ValidateSnapshot(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets, IReadOnlyDictionary<string, string>? severityOverrides, IReadOnlyList<IReadOnlyDictionary<string, string>>? stylesheetAssets, IReadOnlyList<IReadOnlyDictionary<string, byte[]>>? snapshots)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        using var activity = ValidationTelemetry.Source.StartActivity("invoice.validate");
        var outcome = "error";
        try
        {
            var result = ValidateCore(xml, schemas, stylesheets, severityOverrides, stylesheetAssets, snapshots);
            outcome = !result.Complete ? "incomplete" : result.IsValid ? "valid" : "invalid";
            return result;
        }
        finally
        {
            activity?.SetTag("validation.outcome", outcome);
            ValidationTelemetry.Record(outcome, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
    private Result ValidateCore(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets, IReadOnlyDictionary<string, string>? severityOverrides, IReadOnlyList<IReadOnlyDictionary<string, string>>? stylesheetAssets, IReadOnlyList<IReadOnlyDictionary<string, byte[]>>? snapshots)
    {
        if (severityOverrides is not null && severityOverrides.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value is not ("error" or "fatal" or "warning" or "information")))
            throw new ArgumentException("Invalid trusted severity override", nameof(severityOverrides));
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        int diagnosticCharacters = 0;
        static long DiagnosticSize(Issue issue) => new[] { issue.Stage, issue.Severity, issue.Message, issue.Rule, issue.Location, issue.Test }.Sum(field => (long)(field?.Length ?? 0));
        void AddDiagnostic(Issue issue)
        {
            if (issues.Count >= diagnosticLimits.MaxCount)
                throw new DiagnosticLimitException();
            long size = 0;
            foreach (var field in new[] { issue.Stage, issue.Severity, issue.Message, issue.Rule, issue.Location, issue.Test })
            {
                if (field is null)
                    continue;
                if (field.Length > diagnosticLimits.MaxFieldCharacters)
                    throw new DiagnosticLimitException();
                size += field.Length;
            }
            if (size > diagnosticLimits.MaxTotalCharacters - diagnosticCharacters)
                throw new DiagnosticLimitException();
            diagnosticCharacters += (int)size;
            issues.Add(issue);
        }
        Result DiagnosticLimit()
        {
            var marker = new Issue("validation", "error", "Diagnostic limit exceeded");
            long size = DiagnosticSize(marker);
            if (new[] { marker.Stage, marker.Severity, marker.Message }.Any(field => field.Length > diagnosticLimits.MaxFieldCharacters) || size > diagnosticLimits.MaxTotalCharacters)
                return new(issues, false);
            if (issues.Count < diagnosticLimits.MaxCount && diagnosticCharacters + size <= diagnosticLimits.MaxTotalCharacters)
                AddDiagnostic(marker);
            else if (issues.Count > 0 && diagnosticCharacters - DiagnosticSize(issues[^1]) + size <= diagnosticLimits.MaxTotalCharacters)
            {
                diagnosticCharacters -= (int)DiagnosticSize(issues[^1]);
                issues.RemoveAt(issues.Count - 1);
                AddDiagnostic(marker);
            }
            return new(issues, false);
        }
        Result StopWith(Issue issue)
        {
            try
            {
                AddDiagnostic(issue);
            }
            catch (DiagnosticLimitException) { return DiagnosticLimit(); }
            return new(issues, false);
        }
        if (xml.Length > InputLimits.MaxBytes)
            return StopWith(new("xml", "error", "XML input exceeds byte limit"));
        if (schemas.Count == 0 || stylesheets.Count == 0)
            return StopWith(new("configuration", "error", "Missing rule bundle"));
        if (stylesheetAssets is not null && stylesheetAssets.Count != stylesheets.Count)
            return StopWith(new("configuration", "error", "Stylesheet asset registration mismatch"));
        // XmlSchemaSet.Compile mutates the set. Registries reuse a set across requests.
        try
        {
            lock (schemas)
            {
                if (!schemas.IsCompiled)
                    schemas.Compile();
            }
        }
        catch (XmlSchemaException e) { return StopWith(new Issue("configuration", "error", "Schema compilation failed") { Line = e.LineNumber, Column = e.LinePosition }); }
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = InputLimits.MaxCharacters, ValidationType = ValidationType.Schema, Schemas = schemas };
        settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, e) =>
        {
            AddDiagnostic(new Issue("xsd", e.Severity == XmlSeverityType.Error ? "error" : "warning", e.Message) { Line = e.Exception?.LineNumber, Column = e.Exception?.LinePosition });
        };
        // Some platform XSD parsers accept offsets beyond the XML Schema limit.
        // Check only schema-typed temporal values, never arbitrary invoice strings.
        var elementText = new Stack<TemporalSuffix>();
        void CheckTimezone(TemporalSuffix value, IXmlSchemaInfo? info)
        {
            var code = (info?.MemberType ?? info?.SchemaType)?.Datatype?.TypeCode;
            if (code is not (XmlTypeCode.Date or XmlTypeCode.DateTime or XmlTypeCode.Time or XmlTypeCode.GYear or XmlTypeCode.GYearMonth or XmlTypeCode.GMonth or XmlTypeCode.GMonthDay or XmlTypeCode.GDay))
                return;
            if (value.InvalidOffset())
            {
                AddDiagnostic(new("xsd", "error", "Timezone offset exceeds XML Schema limits"));
            }
        }
        try
        {
            using var stream = new MemoryStream(xml);
            using var reader = XmlReader.Create(stream, settings);
            int nodes = 0;
            while (reader.Read())
            {
                if (reader.Depth > InputLimits.MaxDepth)
                {
                    AddDiagnostic(new("xml", "error", "XML nesting exceeds depth limit"));
                    return new(issues, false);
                }
                nodes += 1 + reader.AttributeCount;
                if (nodes > InputLimits.MaxNodes)
                {
                    AddDiagnostic(new("xml", "error", "XML node count exceeds limit"));
                    return new(issues, false);
                }
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0 && !schemas.GlobalElements.Contains(new XmlQualifiedName(reader.LocalName, reader.NamespaceURI)))
                {
                    AddDiagnostic(new("xsd", "error", "Root element is not declared in the selected schema bundle"));
                }
                if (reader.NodeType == XmlNodeType.Element)
                {
                    bool empty = reader.IsEmptyElement;
                    if (reader.HasAttributes)
                    {
                        while (reader.MoveToNextAttribute())
                        {
                            var suffix = new TemporalSuffix();
                            suffix.Append(reader.Value);
                            CheckTimezone(suffix, reader.SchemaInfo);
                        }
                        reader.MoveToElement();
                    }
                    if (empty)
                        CheckTimezone(default, reader.SchemaInfo);
                    else
                        elementText.Push(default);
                }
                else if (reader.NodeType == XmlNodeType.EndElement && elementText.Count > 0)
                {
                    CheckTimezone(elementText.Pop(), reader.SchemaInfo);
                }
                else if (elementText.Count > 0 && reader.NodeType is (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
                {
                    var suffix = elementText.Pop();
                    suffix.Append(reader.Value);
                    elementText.Push(suffix);
                }
            }
        }
        catch (XmlException e)
        {
            var issue = new Issue("xml", "error", e.Message) { Line = e.LineNumber, Column = e.LinePosition };
            // The XML reader also throws XmlException for resource limits, without
            // line information. Such failures do not establish malformed input.
            if (e.LineNumber <= 0) return StopWith(issue);
            try { AddDiagnostic(issue); } catch (DiagnosticLimitException) { return DiagnosticLimit(); }
        }
        catch (DiagnosticLimitException) { return DiagnosticLimit(); }
        if (issues.Any(x => x.Severity == "error"))
            return new Result(issues, false) { RejectedDuringSchema = true };
        XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
        for (int index = 0; index < stylesheets.Count; index++)
        {
            XDocument report;
            try
            {
                if (snapshots is not null)
                {
                    if (schematron is SaxonSchematron snapshotEngine)
                        report = snapshotEngine.EvaluateForValidationSnapshot(xml, stylesheets[index], snapshots[index], diagnosticLimits.MaxCount - issues.Count + 1);
                    else if (schematron is ISnapshotSchematron snapshotProvider)
                        report = snapshotProvider.EvaluateSnapshot(xml, stylesheets[index], snapshots[index].ToDictionary(p => p.Key, p => (byte[])p.Value.Clone(), StringComparer.Ordinal));
                    else
                        throw new InvalidOperationException("Snapshot stylesheet execution required");
                }
                else if (schematron is SaxonSchematron saxon)
                {
                    report = saxon.EvaluateForValidation(xml, stylesheets[index], stylesheetAssets?[index], diagnosticLimits.MaxCount - issues.Count + 1);
                }
                else if (stylesheetAssets is not null)
                {
                    if (schematron is not IVerifiedSchematron verified)
                        throw new InvalidOperationException("Verified stylesheet execution required");
                    report = verified.Evaluate(xml, stylesheets[index], stylesheetAssets[index]);
                }
                else
                    report = schematron.Evaluate(xml, stylesheets[index]);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
            {
                return StopWith(new Issue("schematron", "error", "Rule execution failed (" + e.GetType().Name + ")") { StylesheetIndex = index });
            }
            if (report.Root?.Name != svrl + "schematron-output")
                return StopWith(new Issue("schematron", "error", "Invalid SVRL output") { StylesheetIndex = index });
            foreach (var item in report.Descendants().Where(x => x.Name == svrl + "failed-assert" || x.Name == svrl + "successful-report"))
            {
                var flag = ((string?)item.Attribute("flag") ?? (string?)item.Attribute("role") ?? "").ToLowerInvariant();
                var rule = (string?)item.Attribute("id");
                var severity = flag switch
                {
                    "warning" or "warn" => "warning",
                    "information" or "info" => "information",
                    _ => "error"
                };
                if (rule is not null && severityOverrides is not null && severityOverrides.TryGetValue(rule, out var level))
                    severity = level == "fatal" ? "error" : level;
                try
                {
                    AddDiagnostic(new Issue("schematron", severity, item.Element(svrl + "text")?.Value ?? item.Value, (string?)item.Attribute("id")) { Location = (string?)item.Attribute("location"), Test = (string?)item.Attribute("test"), StylesheetIndex = index });
                }
                catch (DiagnosticLimitException) { return DiagnosticLimit(); }
            }
        }
        return new(issues, true);
    }
}
