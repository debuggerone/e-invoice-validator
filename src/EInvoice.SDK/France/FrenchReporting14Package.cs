// Executes the pinned FNFE 1.4.0.04 Flux 10 schema and stylesheet without fallback.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected upstream schema and executable rule outcomes; external business facts are not established.</summary>
public sealed record FrenchReporting14PackageResult(string Outcome, string InputSha256, bool SchemaChecked, bool RulesChecked, IReadOnlyList<Issue> Issues)
{
    /// <summary>Execution of the package does not establish full legal or business-context conformance.</summary>
    public bool FullCoverageEstablished => false;
}

/// <summary>Loads the exact FNFE 1.4.0.04 Flux 10 assets from a caller-selected local directory.</summary>
public sealed class FrenchReporting14Package
{
    private const string Source = "https://github.com/fnfempe/France_RFE/archive/97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d.zip";
    private const string Transform = "Flux10.xslt";
    private const string TransformHash = "16af5027a6d515af6533ed58babdaf4feb3e0d06d9aab02782f9ac36ddb4879f";
    private static readonly RuleAsset[] Schemas =
    [
        new("xsd/ereporting.xsd", "b6e355094f08e9d90dd6bfaed42319ef490f4dc1a11b1b6b7473b9c35b27d546"),
        new("xsd/parametre.xsd", "5971f3f2080e7057a4034121703ebdf403dda0d8f0e41e33987dc432c8671bad"),
        new("xsd/payment.xsd", "bf41d73aad46efdf8a26699f6dc7777f54051d8795f85faf1272cd2095b9a048"),
        new("xsd/report.xsd", "059cea2615bca67b07df167d3e5b65d8658477f8a12a8723d3fc227f35cb8403"),
        new("xsd/transaction.xsd", "ab5139608ec5754227c37b471cdec3b7434dcb21340d9b8c8d98bfc60e6ec841")
    ];
    private readonly FrenchExchangeSchemaValidator schema;
    private readonly byte[] stylesheet;
    private readonly string stylesheetPath;
    private FrenchReporting14Package(FrenchExchangeSchemaValidator schema, byte[] stylesheet, string stylesheetPath)
    { this.schema = schema; this.stylesheet = stylesheet; this.stylesheetPath = stylesheetPath; }

    /// <summary>Verifies the pinned schema and stylesheet before capturing them for execution.</summary>
    public static FrenchReporting14Package Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = Path.GetFullPath(Path.Combine(directory, Transform));
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 16_000_000) throw new InvalidDataException("Invalid reporting stylesheet size.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(TransformHash)))
            throw new InvalidDataException("FNFE 1.4 reporting stylesheet identity mismatch.");
        var manifest = new RuleAssetManifest("FNFE-1.4.0.04-Flux10", Source, "Apache-2.0", Schemas);
        var schema = new FrenchExchangeSchemaValidator(directory, manifest, "xsd/ereporting.xsd", "Report", "");
        return new(schema, bytes, path);
    }

    /// <summary>Checks one immutable snapshot against the selected schema and original upstream stylesheet.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var limits = inputLimits ?? new XmlInputLimits();
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (xml.Length > limits.MaxBytes)
            return new("incomplete", "", false, false, [new Issue("france-reporting-1.4", "information", "The report exceeds the configured byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var digest = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        // The constructor uses a compiled-in pinned manifest rather than a descriptor.
        // Check validates the configured Report root and captured schema set directly.
        var xsd = schema.Check(snapshot, limits);
        if (!xsd.Complete) return new("incomplete", digest, false, false, xsd.Issues);
        if (!xsd.SchemaConformant) return new("rejected", digest, true, false, xsd.Issues);
        try
        {
            var engine = new SaxonSchematron(40_000_000, limits);
            var stylesheetUri = new Uri(stylesheetPath).AbsoluteUri;
            var report = engine.EvaluateSnapshot(snapshot, stylesheetPath, new Dictionary<string, byte[]> { [stylesheetUri] = stylesheet });
            XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
            if (report.Root?.Name != svrl + "schematron-output") throw new InvalidDataException("Invalid SVRL output.");
            var issues = new List<Issue>(xsd.Issues);
            foreach (var item in report.Descendants().Where(x => x.Name == svrl + "failed-assert" || x.Name == svrl + "successful-report"))
            {
                if (issues.Count >= 999)
                {
                    issues.Add(new Issue("france-reporting-1.4", "information", "Rule diagnostics exceeded the output limit."));
                    return new(issues.Any(i => i.Severity == "error") ? "rejected" : "incomplete", digest, true, false, issues.AsReadOnly());
                }
                var flag = ((string?)item.Attribute("flag") ?? (string?)item.Attribute("role") ?? "").ToLowerInvariant();
                var severity = flag is "warning" or "warn" ? "warning" : flag is "information" or "info" ? "information" : "error";
                issues.Add(new Issue("france-reporting-1.4", severity, item.Element(svrl + "text")?.Value ?? item.Value, (string?)item.Attribute("id"))
                    { Location = (string?)item.Attribute("location"), Test = (string?)item.Attribute("test") });
            }
            return new(issues.Any(i => i.Severity == "error") ? "rejected" : "incomplete", digest, true, true, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
        {
            return new("incomplete", digest, true, false, [.. xsd.Issues, new Issue("france-reporting-1.4", "information", "The pinned reporting stylesheet could not be executed.")]);
        }
    }
}
