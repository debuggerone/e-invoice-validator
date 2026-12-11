// Checks a French public-platform exchange document against an explicitly trusted schema bundle.

using System.Xml;
using System.Xml.Schema;
using EInvoice.Validation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EInvoice.SDK.France;

/// <summary>Schema-level evidence only; this does not assert French legal or business-rule conformance.</summary>
public sealed record FrenchSchemaCheckResult(bool Complete, bool SchemaConformant, IReadOnlyList<Issue> Issues);

/// <summary>Versioned local schema descriptor; its exact bytes require independent authentication.</summary>
public sealed record FrenchSchemaPackageDefinition(RuleAssetManifest Manifest, string Entry, string RootName, string RootNamespace,
    IReadOnlyList<string> PreloadedSchemas, IReadOnlyList<string> TrustedInternalDtdSchemas, IReadOnlyDictionary<string, string>? SchemaAliases = null);

/// <summary>
/// Validates the exact caller-selected French exchange schema using verified local dependencies.
/// The trusted manifest, entry and any DTD exceptions must be provisioned independently of the invoice.
/// </summary>
public sealed class FrenchExchangeSchemaValidator
{
    private readonly XmlSchemaSet schemas;
    private readonly string rootName;
    private readonly string rootNamespace;
    /// <summary>SHA-256 of the authenticated descriptor, or null when constructed from explicit in-memory settings.</summary>
    public string? DescriptorSha256 { get; private init; }

    /// <summary>Loads exact descriptor bytes after matching an independently trusted SHA-256 identity.</summary>
    public static FrenchExchangeSchemaValidator Load(string root, byte[] descriptor, string trustedSha256)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Length is 0 or > 4_000_000)
            throw new InvalidDataException("Invalid French schema descriptor size.");
        descriptor = (byte[])descriptor.Clone();
        if (trustedSha256 is null || trustedSha256.Length != 64 ||
            !trustedSha256.All(char.IsAsciiHexDigit) ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(descriptor), Convert.FromHexString(trustedSha256)))
            throw new InvalidDataException("French schema descriptor identity mismatch.");
        using (var document = JsonDocument.Parse(descriptor, new JsonDocumentOptions { MaxDepth = 32 }))
            RejectDuplicateProperties(document.RootElement);
        var options = new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        var definition = JsonSerializer.Deserialize<FrenchSchemaPackageDefinition>(descriptor, options)
            ?? throw new InvalidDataException("Missing French schema definition.");
        if (definition.Manifest is null || definition.PreloadedSchemas is null || definition.TrustedInternalDtdSchemas is null)
            throw new InvalidDataException("Incomplete French schema definition.");
        return new(root, definition.Manifest, definition.Entry, definition.RootName, definition.RootNamespace, definition.PreloadedSchemas, definition.TrustedInternalDtdSchemas, definition.SchemaAliases)
        {
            DescriptorSha256 = Convert.ToHexString(SHA256.HashData(descriptor)).ToLowerInvariant()
        };
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate French schema descriptor property.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
    }

    public FrenchExchangeSchemaValidator(string trustedRoot, RuleAssetManifest trustedManifest, string entry, string rootName, string rootNamespace,
        IReadOnlyList<string>? preloadedSchemas = null, IReadOnlyList<string>? trustedInternalDtdSchemas = null, IReadOnlyDictionary<string, string>? schemaAliases = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedRoot);
        ArgumentNullException.ThrowIfNull(trustedManifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootName);
        ArgumentNullException.ThrowIfNull(rootNamespace);
        if (rootNamespace.Length > 0 && string.IsNullOrWhiteSpace(rootNamespace))
            throw new ArgumentException("The root namespace must be empty or a non-blank namespace.", nameof(rootNamespace));
        this.rootName = rootName;
        this.rootNamespace = rootNamespace;
        schemas = VerifiedSchemaLoader.Load(trustedRoot, trustedManifest, entry, preloadedSchemas, trustedInternalDtdSchemas, aliases: schemaAliases);
        if (!schemas.GlobalElements.Contains(new XmlQualifiedName(rootName, rootNamespace)))
            throw new InvalidDataException("The selected schema does not declare the configured root element.");
    }

    public FrenchSchemaCheckResult Check(byte[] xml) => Check(xml, new XmlInputLimits());

    /// <summary>Checks an exchange document with explicit bounded XML input limits.</summary>
    public FrenchSchemaCheckResult Check(byte[] xml, XmlInputLimits inputLimits)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(inputLimits);
        if (inputLimits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || inputLimits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (xml.Length > inputLimits.MaxBytes) return new(false, false, [new Issue("xml", "error", "XML exceeds the input byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var issues = new List<Issue>();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = inputLimits.MaxCharacters,
            ValidationType = ValidationType.Schema,
            Schemas = schemas
        };
        settings.ValidationEventHandler += (_, error) =>
        {
            if (issues.Count >= 1000) throw new InvalidDataException("Schema diagnostic limit exceeded.");
            var message = error.Message.Length > 4096 ? error.Message[..4096] : error.Message;
            issues.Add(new Issue("xsd", error.Severity == XmlSeverityType.Error ? "error" : "warning", message)
            {
                Line = error.Exception?.LineNumber,
                Column = error.Exception?.LinePosition
            });
        };
        try
        {
            using var input = new MemoryStream(snapshot, writable: false);
            using var reader = XmlReader.Create(input, settings);
            var nodes = 0;
            while (reader.Read())
            {
                nodes += 1 + reader.AttributeCount;
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0 &&
                    (reader.LocalName != rootName || reader.NamespaceURI != rootNamespace))
                    return new(true, false, [new Issue("xsd", "error", "Document root does not match the selected French exchange schema.")]);
                if (nodes > 500_000 || reader.Depth > 128)
                    return new(false, false, [new Issue("xml", "error", "XML structure exceeds the configured limit.")]);
            }
            return new(true, !issues.Any(issue => issue.Severity == "error"), issues.AsReadOnly());
        }
        catch (XmlException ex)
        {
            if (issues.Count < 1000) issues.Add(new Issue("xml", "error", "Malformed or prohibited XML.") { Line = ex.LineNumber, Column = ex.LinePosition });
            return new(false, false, issues.AsReadOnly());
        }
        catch (InvalidDataException)
        {
            return new(false, false, issues.AsReadOnly());
        }
        catch (XmlSchemaException)
        {
            return new(false, false, [new Issue("xsd", "error", "Schema validation could not be completed.")]);
        }
    }
}
