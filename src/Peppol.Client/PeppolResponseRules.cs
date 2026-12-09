using System.Text.Json;
using EInvoice.Validation;

namespace Peppol.Client;

internal static class PeppolResponseRulesProfile
{
    public static int Kind(Peppol.Core.Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (capability.DocumentType.Contains("##urn:fdc:peppol.eu:poacc:trns:invoice_response:3::", StringComparison.Ordinal)) return 111;
        if (capability.DocumentType.Contains("##urn:fdc:peppol.eu:poacc:trns:mlr:3::", StringComparison.Ordinal)) return 71;
        return 0;
    }

    public static void ValidateRouting(Peppol.Core.Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Payload is null || message.Payload.Length is 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid response document size.");
        using var source = new MemoryStream(message.Payload, writable: false);
        using var reader = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings
        { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 });
        var root = System.Xml.Linq.XDocument.Load(reader).Root;
        System.Xml.Linq.XNamespace ubl = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        System.Xml.Linq.XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        if (root?.Name != ubl + "ApplicationResponse") throw new InvalidDataException("Invalid response document root.");
        var customization = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
        var profile = root.Elements(cbc + "ProfileID").Take(2).ToArray();
        if (customization.Length != 1 || profile.Length != 1 || profile[0].Value != message.Capability.Process ||
            message.Capability.DocumentType != ubl.NamespaceName + "::ApplicationResponse##" + customization[0].Value + "::2.1")
            throw new InvalidDataException("Response document identifiers do not match authenticated routing.");
    }
}

/// <summary>Explicitly selected, hash-bound T111/T71 XSD and compiled Schematron package.</summary>
public sealed class PeppolResponseRules
{
    private sealed record Package(string Version, string SourceCommit, RuleAsset[] Assets, string Schema,
        string[] SchemaPreloads, string[] InternalDtdSchemas, string T111, string T71);
    private readonly System.Xml.Schema.XmlSchemaSet _schemas;
    private readonly Validator _validator = new(new SaxonSchematron());
    private readonly string _t111;
    private readonly string _t71;
    private readonly IReadOnlyDictionary<string, string> _assets;
    public const string SourceCommit = "08e0408427c858f7bebc372ea92f34252f799ce9";
    public const string Version = "poacc-3.1-08e04084";

    public PeppolResponseRules(string packageRoot)
    {
        var root = Path.GetFullPath(packageRoot);
        var configPath = Path.Combine(root, "response-rules.json");
        var info = new FileInfo(configPath);
        if (info.Length > 1024 * 1024) throw new InvalidDataException("Response package manifest is too large.");
        var package = JsonSerializer.Deserialize<Package>(File.ReadAllText(configPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Invalid response package manifest.");
        if (package.Version != Version || package.SourceCommit != SourceCommit || package.Assets is null ||
            package.SchemaPreloads is null || package.InternalDtdSchemas is null)
            throw new InvalidDataException("Unsupported response rule package version or source.");
        var manifest = new RuleAssetManifest(package.Version, "https://github.com/OpenPEPPOL/poacc-upgrade-3", "See upstream terms", package.Assets);
        manifest.Verify(root);
        if (!package.Assets.Any(x => x.Path == package.T111) || !package.Assets.Any(x => x.Path == package.T71))
            throw new InvalidDataException("Compiled response rules are missing from the asset manifest.");
        _schemas = VerifiedSchemaLoader.Load(root, manifest, package.Schema, package.SchemaPreloads, package.InternalDtdSchemas);
        _t111 = Path.Combine(root, package.T111);
        _t71 = Path.Combine(root, package.T71);
        _assets = package.Assets.ToDictionary(x => new Uri(Path.Combine(root, x.Path)).AbsoluteUri, x => x.Sha256, StringComparer.Ordinal);
    }

    public Result ValidateInvoiceResponse(byte[] xml) => Validate(xml, _t111);
    public Result ValidateMessageResponse(byte[] xml) => Validate(xml, _t71);
    private Result Validate(byte[] xml, string stylesheet) => _validator.Validate(xml, _schemas, [stylesheet], null, [_assets]);
}
