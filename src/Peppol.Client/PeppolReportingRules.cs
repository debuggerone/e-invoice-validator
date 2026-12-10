// Applies validation rules to Peppol reporting documents.

using System.Text.Json;
using EInvoice.Validation;

namespace Peppol.Client;

/// <summary>Verified OpenPeppol TSR 1.0.4 and EUSR 1.1.4 report rules.</summary>
public sealed class PeppolReportingRules
{
    private sealed record Package(string Version, string SourceCommit, RuleAsset[] Assets);
    private readonly System.Xml.Schema.XmlSchemaSet _tsrSchema;
    private readonly System.Xml.Schema.XmlSchemaSet _eusrSchema;
    private readonly string _tsr;
    private readonly string _eusr;
    private readonly IReadOnlyDictionary<string, string> _assets;
    private readonly Validator _validator = new(new SaxonSchematron());

    public PeppolReportingRules(string root)
    {
        root = Path.GetFullPath(root);
        var path = Path.Combine(root, "report-rules.json");
        if (new FileInfo(path).Length > 1024 * 1024)
            throw new InvalidDataException("Reporting rule manifest too large.");
        var package = JsonSerializer.Deserialize<Package>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Invalid reporting rule manifest.");
        if (package.Version != "tsr-1.0.4-eusr-1.1.4" || package.SourceCommit != "5829a42e67f57c7c17de762a14cd202127b4a1d7" || package.Assets is null)
            throw new InvalidDataException("Unexpected reporting rule package version.");
        var manifest = new RuleAssetManifest(package.Version, "https://github.com/OpenPEPPOL/edec-reporting", "See upstream terms", package.Assets);
        manifest.Verify(root);
        _tsrSchema = VerifiedSchemaLoader.Load(root, manifest, "tsr.xsd");
        _eusrSchema = VerifiedSchemaLoader.Load(root, manifest, "eusr.xsd");
        _tsr = Path.Combine(root, "tsr.xslt");
        _eusr = Path.Combine(root, "eusr.xslt");
        _assets = package.Assets.ToDictionary(x => new Uri(Path.Combine(root, x.Path)).AbsoluteUri, x => x.Sha256, StringComparer.Ordinal);
    }
    public Result ValidateTransaction(byte[] xml) => _validator.Validate(xml, _tsrSchema, [_tsr], null, [_assets]);
    public Result ValidateEndUser(byte[] xml) => _validator.Validate(xml, _eusrSchema, [_eusr], null, [_assets]);
}
