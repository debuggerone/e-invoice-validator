// Applies validation rules to Peppol response documents.

using System.Text.Json;
using EInvoice.Validation;

namespace Peppol.Client;

internal static class PeppolResponseRulesProfile
{
    public static int Kind(Peppol.Core.Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (capability.DocumentType.Contains("##urn:fdc:peppol.eu:poacc:trns:invoice_response:3::", StringComparison.Ordinal))
            return 111;
        if (capability.DocumentType.Contains("##urn:fdc:peppol.eu:poacc:trns:mlr:3::", StringComparison.Ordinal))
            return 71;
        return 0;
    }

    public static void ValidateRouting(Peppol.Core.Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Payload is null || message.Payload.Length is 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid response document size.");
        using var source = new MemoryStream(message.Payload, writable: false);
        using var reader = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4 * 1024 * 1024
        });
        var root = System.Xml.Linq.XDocument.Load(reader).Root;
        System.Xml.Linq.XNamespace ubl = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        System.Xml.Linq.XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        if (root?.Name != ubl + "ApplicationResponse")
            throw new InvalidDataException("Invalid response document root.");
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
    private readonly IReadOnlyDictionary<string, HashSet<string>> _t111Lists;
    public const string SourceCommit = "08e0408427c858f7bebc372ea92f34252f799ce9";
    public const string Version = "poacc-3.1-08e04084";

    public PeppolResponseRules(string packageRoot)
    {
        var root = Path.GetFullPath(packageRoot);
        var configPath = Path.Combine(root, "response-rules.json");
        var info = new FileInfo(configPath);
        if (info.Length > 1024 * 1024)
            throw new InvalidDataException("Response package manifest is too large.");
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
        _t111Lists = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["OPStatusReason"] = ReadList(root, package.Assets, "OPStatusReason", "a567fee725b6eaec5ab99c4962c63e0d17bcf2c8d6ca3ba19e97bc977c92ef9c"),
            ["OPStatusAction"] = ReadList(root, package.Assets, "OPStatusAction", "26851860b8983839f96b1a113bbca295b67c62d13b51a12f4143bc8c47e68f2c"),
            ["UNCL4343-T111"] = ReadList(root, package.Assets, "UNCL4343-T111", "a3062fb8ee9fbc510f5791e9fa7eb77a8703c51fa48ee259683667f97da817e3"),
            ["ClarificationListID"] = ReadList(root, package.Assets, "ClarificationListID", "b6dddfe07797d664f4a103100cb10b17de81bc7340f1b3dea2c888173c8623e4")
        };
    }

    public Result ValidateInvoiceResponse(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length is 0 or > 4 * 1024 * 1024)
            return new Result([new Issue("configuration", "error", "Invalid response document size.")], false);
        var result = Validate(xml, _t111);
        if (!result.Complete)
            return result;
        using var source = new MemoryStream(xml, writable: false);
        using var reader = System.Xml.XmlReader.Create(source, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4 * 1024 * 1024
        });
        var document = System.Xml.Linq.XDocument.Load(reader);
        System.Xml.Linq.XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var issues = new List<Issue>(result.Issues);
        foreach (var code in document.Descendants(cbc + "ResponseCode"))
        {
            if (issues.Count >= 1000)
                return new Result(issues.AsReadOnly(), false);
            if (!_t111Lists["UNCL4343-T111"].Contains(code.Value.Trim()))
                issues.Add(new Issue("codelist", "error", "Invoice response status is not in the pinned T111 list.", "T111-STATUS-CODE"));
        }
        foreach (var code in document.Descendants(cbc + "StatusReasonCode"))
        {
            if (issues.Count >= 1000)
                return new Result(issues.AsReadOnly(), false);
            var listId = ((string?)code.Attribute("listID"))?.Trim();
            if (listId is null || !_t111Lists["ClarificationListID"].Contains(listId) ||
                !_t111Lists.TryGetValue(listId, out var values) || !values.Contains(code.Value.Trim()))
                issues.Add(new Issue("codelist", "error", "Clarification code is not in the selected pinned T111 list.", "T111-CLARIFICATION-CODE"));
        }
        return new Result(issues.AsReadOnly(), result.Complete);
    }
    public Result ValidateMessageResponse(byte[] xml) => Validate(xml, _t71);
    private Result Validate(byte[] xml, string stylesheet) => _validator.Validate(xml, _schemas, [stylesheet], null, [_assets]);

    private static HashSet<string> ReadList(string root, IReadOnlyList<RuleAsset> assets, string name, string expectedHash)
    {
        var relative = "codelists/" + name + ".xml";
        var matching = assets.Where(x => x.Path == relative).ToArray();
        if (matching.Length != 1 || !string.Equals(matching[0].Sha256, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Missing pinned T111 code list: " + name);
        using var stream = File.OpenRead(Path.Combine(root, relative));
        if (stream.Length is <= 0 or > 1_000_000)
            throw new InvalidDataException("Invalid T111 code-list size.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Security.Cryptography.SHA256.HashData(bytes), Convert.FromHexString(expectedHash)))
            throw new InvalidDataException("T111 code-list hash mismatch: " + name);
        using var input = new MemoryStream(bytes, writable: false);
        using var reader = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1_000_000
        });
        var rootNode = System.Xml.Linq.XDocument.Load(reader).Root;
        System.Xml.Linq.XNamespace ns = "urn:fdc:difi.no:2017:vefa:structure:CodeList-1";
        if (rootNode?.Name != ns + "CodeList" || rootNode.Element(ns + "Identifier")?.Value != name)
            throw new InvalidDataException("Unexpected T111 code-list identity: " + name);
        var codes = rootNode.Elements(ns + "Code").Select(x => x.Element(ns + "Id")?.Value).ToArray();
        if (codes.Length == 0 || codes.Any(string.IsNullOrWhiteSpace) || codes.Distinct(StringComparer.Ordinal).Count() != codes.Length)
            throw new InvalidDataException("Invalid T111 code list: " + name);
        return codes.Select(x => x!).ToHashSet(StringComparer.Ordinal);
    }
}
