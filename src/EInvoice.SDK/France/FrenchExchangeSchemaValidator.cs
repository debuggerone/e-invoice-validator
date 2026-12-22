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
    IReadOnlyList<string> PreloadedSchemas, IReadOnlyList<string> TrustedInternalDtdSchemas, IReadOnlyDictionary<string, string>? SchemaAliases = null)
{
    /// <summary>Exact invoice or CDAR profile identifiers independently approved for this schema edition.</summary>
    public IReadOnlyList<string>? DocumentIdentifiers { get; init; }
    /// <summary>Exact permitted process identifiers, or null when the descriptor makes no process binding.</summary>
    public IReadOnlyList<string>? ProcessIdentifiers { get; init; }
    /// <summary>Inclusive applicability bounds for a caller-supplied assessment date.</summary>
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidThrough { get; init; }
    /// <summary>Caller-authenticated identity of the source archive, when known; this does not prove its origin or licensing.</summary>
    public string? SourceArchiveSha256 { get; init; }
}

/// <summary>
/// Validates the exact caller-selected French exchange schema using verified local dependencies.
/// The trusted manifest, entry and any DTD exceptions must be provisioned independently of the invoice.
/// </summary>
public sealed class FrenchExchangeSchemaValidator
{
    private readonly XmlSchemaSet schemas;
    private readonly string rootName;
    private readonly string rootNamespace;
    private IReadOnlySet<string>? documentIdentifiers;
    private IReadOnlySet<string>? processIdentifiers;
    private DateOnly? validFrom, validThrough;
    private DateOnly? assessmentDate;
    private bool dgfipInvoiceSchema;
    private bool explicitlySelectedSchema;
    /// <summary>SHA-256 of the authenticated descriptor, or null when constructed from explicit in-memory settings.</summary>
    public string? DescriptorSha256 { get; private init; }
    /// <summary>Source archive identity asserted by the authenticated descriptor, if supplied.</summary>
    public string? SourceArchiveSha256 { get; private init; }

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
        if (definition.ValidFrom is DateOnly start && definition.ValidThrough is DateOnly end && start > end)
            throw new InvalidDataException("Invalid schema applicability interval.");
        if (definition.SourceArchiveSha256 is { } archiveHash &&
            (archiveHash.Length != 64 || !archiveHash.All(char.IsAsciiHexDigit)))
            throw new InvalidDataException("Invalid schema source archive identity.");
        if (definition.Manifest.Version is string version && version.StartsWith("DGFiP-3.2-", StringComparison.Ordinal))
        {
            if (version is not ("DGFiP-3.2-base-cii" or "DGFiP-3.2-full-cii" or "DGFiP-3.2-base-invoice" or
                "DGFiP-3.2-base-creditnote" or "DGFiP-3.2-full-invoice" or "DGFiP-3.2-full-creditnote" or "DGFiP-3.2-ereporting") ||
                definition.Manifest.Source != "https://www.impots.gouv.fr/sites/default/files/media/1_metier/2_professionnel/EV/2_gestion/290_facturation_electronique/specification_externes_b2b/specifications-externes-v3.2.zip")
                throw new InvalidDataException("Unsupported DGFiP 3.2 schema identity or source.");
        }
        if (definition.Manifest.Version is string candidate && candidate.StartsWith("DGFiP-3.3-", StringComparison.Ordinal))
        {
            if (candidate is not ("DGFiP-3.3-base-invoice" or "DGFiP-3.3-base-creditnote" or
                "DGFiP-3.3-full-invoice" or "DGFiP-3.3-full-creditnote" or "DGFiP-3.3-ereporting") ||
                definition.Manifest.Source != "https://www.impots.gouv.fr/sites/default/files/media/1_metier/2_professionnel/EV/2_gestion/290_facturation_electronique/specification_externes_b2b/specifications-externes-fe_v3.3.zip")
                throw new InvalidDataException("Unsupported DGFiP 3.3 schema identity or source.");
        }
        if (definition.Manifest.Version == "FNFE-1.4.0.04-CDAR-D22B" &&
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(descriptor), Convert.FromHexString("7974a151b3af81b19e03b2a42ff9c2e136866f5ee866c021b260aa8e58225e53")))
            throw new InvalidDataException("Historical FNFE CDAR schema descriptor does not match the pinned package.");
        CheckDgfipInvoiceInventory(definition);
        CheckDgfipReportingInventory(definition);
        return new(root, definition.Manifest, definition.Entry, definition.RootName, definition.RootNamespace, definition.PreloadedSchemas, definition.TrustedInternalDtdSchemas, definition.SchemaAliases)
        {
            DescriptorSha256 = Convert.ToHexString(SHA256.HashData(descriptor)).ToLowerInvariant(),
            SourceArchiveSha256 = definition.SourceArchiveSha256?.ToLowerInvariant(),
            dgfipInvoiceSchema = definition.Manifest.Version is "DGFiP-3.2-base-cii" or "DGFiP-3.2-full-cii" or "DGFiP-3.2-base-invoice" or "DGFiP-3.2-base-creditnote" or "DGFiP-3.2-full-invoice" or "DGFiP-3.2-full-creditnote" or
                "DGFiP-3.3-base-invoice" or "DGFiP-3.3-base-creditnote" or "DGFiP-3.3-full-invoice" or "DGFiP-3.3-full-creditnote",
            documentIdentifiers = CaptureIdentifiers(definition.DocumentIdentifiers),
            processIdentifiers = CaptureIdentifiers(definition.ProcessIdentifiers),
            validFrom = definition.ValidFrom,
            validThrough = definition.ValidThrough
        };
    }

    private static string ArchiveDigest(string version) =>
        version.StartsWith("DGFiP-3.3-", StringComparison.Ordinal)
            ? "fb3409c72ed61ff0346837dc6fa6dbec4f5c70f64f2e303970a87bd6b54c7be2"
            : "cd8f6e817e37f329e6f62a35aa131b78a51379bec953445b774fa8adbaaa3862";

    private static void CheckDgfipInvoiceInventory(FrenchSchemaPackageDefinition definition)
    {
        var binding = definition.Manifest.Version switch
        {
            "DGFiP-3.2-base-cii" => ("uncefact/data/standard/F1BASE_CrossIndustryInvoice_100pD22B.xsd", "CrossIndustryInvoice", "2bd5cf0b53262262cc353bf9e58ead150568f541a28068e908523a1dbead8b80", 54, ""),
            "DGFiP-3.2-full-cii" => ("uncefact/data/standard/F1FULL_CrossIndustryInvoice_100pD22B.xsd", "CrossIndustryInvoice", "ae512350abe0920c1c9defb81158336e81376dcd5a9b61174ba6e1d5a0571b94", 54, ""),
            "DGFiP-3.2-base-invoice" or "DGFiP-3.3-base-invoice" => ("F1BASE_UBL-invoice-2.1.xsd", "Invoice", "15225e00baa2e9fd8e5490ec3b92441e66e1eef958ddeae4cdc6c71a4e0d2162", 16, "BASE"),
            "DGFiP-3.2-base-creditnote" or "DGFiP-3.3-base-creditnote" => ("F1BASE_UBL-CreditNote-2.1.xsd", "CreditNote", "15225e00baa2e9fd8e5490ec3b92441e66e1eef958ddeae4cdc6c71a4e0d2162", 16, "BASE"),
            "DGFiP-3.2-full-invoice" or "DGFiP-3.3-full-invoice" => ("F1FULL_UBL_invoice-2.1.xsd", "Invoice", "dca1426f18b6651b011399a063b7e183c7eb7fe55d0b32f45e7f97090078e82c", 16, "FULL"),
            "DGFiP-3.2-full-creditnote" or "DGFiP-3.3-full-creditnote" => ("F1FULL_UBL_CreditNote-2.1.xsd", "CreditNote", "dca1426f18b6651b011399a063b7e183c7eb7fe55d0b32f45e7f97090078e82c", 16, "FULL"),
            _ => default
        };
        if (binding.Item1 is null) return;
        var (entry, root, inventoryHash, count, level) = binding;
        var ubl = level.Length != 0;
        var ns = ubl ? "urn:oasis:names:specification:ubl:schema:xsd:" + root + "-2" : "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        const string signature = "common/UBL-xmldsig-core-schema-2.1.xsd";
        var aliases = definition.SchemaAliases;
        var assets = definition.Manifest.Assets;
        if (!string.Equals(definition.SourceArchiveSha256, ArchiveDigest(definition.Manifest.Version), StringComparison.OrdinalIgnoreCase) ||
            definition.Entry != entry || definition.RootName != root || definition.RootNamespace != ns ||
            !definition.PreloadedSchemas.SequenceEqual(ubl ? new[] { signature } : Array.Empty<string>(), StringComparer.Ordinal) ||
            !definition.TrustedInternalDtdSchemas.SequenceEqual(ubl ? new[] { signature } : Array.Empty<string>(), StringComparer.Ordinal) ||
            (ubl ? aliases is null || aliases.Count != 1 || !aliases.TryGetValue("common/UBL-CommonBasicComponents-2.1.xsd", out var target) || target != "common/F1" + level + "_UBL-CommonBasicComponents-2.1.xsd" : aliases is { Count: > 0 }) ||
            assets is null || assets.Count != count || assets.Any(a => a is null || string.IsNullOrEmpty(a.Path) || a.Path.Contains('\n') || a.Path.Contains('\r') || a.Sha256 is null || a.Sha256.Length != 64 || !a.Sha256.All(char.IsAsciiHexDigit)) ||
            assets.Select(a => a.Path).Distinct(StringComparer.Ordinal).Count() != count)
            throw new InvalidDataException("DGFiP invoice schema inventory does not match the pinned archive.");
        var inventory = string.Concat(assets.OrderBy(a => a.Path, StringComparer.Ordinal).Select(a => a.Path + "\n" + a.Sha256.ToLowerInvariant() + "\n"));
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(inventory)), Convert.FromHexString(inventoryHash)))
            throw new InvalidDataException("DGFiP invoice schema inventory does not match the pinned archive.");
    }

    private static void CheckDgfipReportingInventory(FrenchSchemaPackageDefinition definition)
    {
        if (definition.Manifest.Version is not ("DGFiP-3.2-ereporting" or "DGFiP-3.3-ereporting")) return;
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ereporting.xsd"] = "b6e355094f08e9d90dd6bfaed42319ef490f4dc1a11b1b6b7473b9c35b27d546",
            ["parametre.xsd"] = "5971f3f2080e7057a4034121703ebdf403dda0d8f0e41e33987dc432c8671bad",
            ["payment.xsd"] = "bf41d73aad46efdf8a26699f6dc7777f54051d8795f85faf1272cd2095b9a048",
            ["report.xsd"] = "059cea2615bca67b07df167d3e5b65d8658477f8a12a8723d3fc227f35cb8403",
            ["transaction.xsd"] = definition.Manifest.Version == "DGFiP-3.3-ereporting"
                ? "d668975271d65b7b866b4ef2d412bd3fd1b8993d4d652b12707208776e41feb6"
                : "ab5139608ec5754227c37b471cdec3b7434dcb21340d9b8c8d98bfc60e6ec841"
        };
        var assets = definition.Manifest.Assets;
        if (!string.Equals(definition.SourceArchiveSha256, ArchiveDigest(definition.Manifest.Version), StringComparison.OrdinalIgnoreCase) ||
            definition.Entry != "ereporting.xsd" || definition.RootName != "Report" || definition.RootNamespace != "" ||
            definition.PreloadedSchemas.Count != 0 || definition.TrustedInternalDtdSchemas.Count != 0 ||
            definition.SchemaAliases is { Count: > 0 } || assets is null || assets.Count != expected.Count ||
            assets.Any(a => a is null || string.IsNullOrEmpty(a.Path) || !expected.TryGetValue(a.Path, out var hash) || !string.Equals(a.Sha256, hash, StringComparison.OrdinalIgnoreCase)) ||
            assets.Select(a => a.Path).Distinct(StringComparer.Ordinal).Count() != expected.Count)
            throw new InvalidDataException("DGFiP reporting schema inventory does not match the pinned archive.");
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

    private static IReadOnlySet<string>? CaptureIdentifiers(IReadOnlyList<string>? identifiers)
    {
        if (identifiers is null) return null;
        if (identifiers.Count is 0 or > 100 || identifiers.Any(string.IsNullOrWhiteSpace) ||
            identifiers.Any(id => id.Length > 1024) || identifiers.Distinct(StringComparer.Ordinal).Count() != identifiers.Count)
            throw new InvalidDataException("Invalid schema profile identifier binding.");
        return new HashSet<string>(identifiers, StringComparer.Ordinal);
    }

    /// <summary>Returns a separate schema selection with the caller-supplied assessment date for composite and builder checks.</summary>
    /// <remarks>The date does not authenticate applicability and does not change the generic schema-only Check method.
    /// Explicit date overloads use their own argument instead of this selection.</remarks>
    public FrenchExchangeSchemaValidator WithAssessmentDate(DateOnly date)
    {
        var copy = (FrenchExchangeSchemaValidator)MemberwiseClone();
        copy.assessmentDate = date;
        return copy;
    }

    /// <summary>Selects the authenticated DGFiP schema explicitly when no verified profile binding is available.</summary>
    /// <remarks>The result establishes structural conformance to the selected schema only; the caller determines its applicability.</remarks>
    public FrenchExchangeSchemaValidator WithExplicitDgfipSchemaSelection()
    {
        if (!dgfipInvoiceSchema || DescriptorSha256 is null)
            throw new InvalidOperationException("Explicit selection requires an authenticated DGFiP invoice schema.");
        var copy = (FrenchExchangeSchemaValidator)MemberwiseClone();
        copy.explicitlySelectedSchema = true;
        return copy;
    }

    private static FrenchSchemaCheckResult Unbound() => new(false, false,
        [new Issue("schema-selection", "information", "Selected schema is not bound to this document syntax and profile.")]);

    /// <summary>Checks an invoice only when its detected syntax and exact profile are bound by the authenticated descriptor.</summary>
    public FrenchSchemaCheckResult CheckInvoice(byte[] xml, XmlInputLimits inputLimits) => CheckInvoice(xml, inputLimits, assessmentDate);

    /// <summary>Checks an invoice using an independently supplied schema assessment date.</summary>
    public FrenchSchemaCheckResult CheckInvoice(byte[] xml, XmlInputLimits inputLimits, DateOnly? assessmentDate) => CheckProfiled(xml, inputLimits, false, assessmentDate);

    /// <summary>Checks a CDAR message only when its exact profile is bound by the authenticated descriptor.</summary>
    public FrenchSchemaCheckResult CheckCdar(byte[] xml, XmlInputLimits inputLimits) => CheckCdar(xml, inputLimits, assessmentDate);

    /// <summary>Checks CDAR using an independently supplied schema assessment date.</summary>
    public FrenchSchemaCheckResult CheckCdar(byte[] xml, XmlInputLimits inputLimits, DateOnly? assessmentDate) => CheckProfiled(xml, inputLimits, true, assessmentDate);

    private FrenchSchemaCheckResult CheckProfiled(byte[] xml, XmlInputLimits limits, bool cdar, DateOnly? assessmentDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(limits);
        if (xml.Length > limits.MaxBytes) return Unbound();
        var snapshot = (byte[])xml.Clone();
        var detected = ProfileDetection.Detect(snapshot, limits);
        if (detected.Identity is not { } identity || DescriptorSha256 is null ||
            (documentIdentifiers is null ? !explicitlySelectedSchema : !documentIdentifiers.Contains(identity.SpecificationId)) || !InPeriod(assessmentDate) ||
            (processIdentifiers is not null && (identity.ProcessId is null || !processIdentifiers.Contains(identity.ProcessId)))) return Unbound();
        var expected = identity.Syntax switch
        {
            InvoiceSyntax.CrossIndustryInvoice when !cdar => ("CrossIndustryInvoice", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"),
            InvoiceSyntax.UblInvoice when !cdar => ("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"),
            InvoiceSyntax.UblCreditNote when !cdar => ("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"),
            InvoiceSyntax.CrossDomainAcknowledgementAndResponse when cdar => ("CrossDomainAcknowledgementAndResponse", "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100"),
            _ => ("", "")
        };
        return expected.Item1 == rootName && expected.Item2 == rootNamespace ? Check(snapshot, limits) : Unbound();
    }

    private bool InPeriod(DateOnly? assessmentDate) =>
        (validFrom is null && validThrough is null) || (assessmentDate is DateOnly date &&
            (validFrom is null || date >= validFrom.Value) && (validThrough is null || date <= validThrough.Value));

    /// <summary>Checks a reporting document only against a selected Report schema.</summary>
    public FrenchSchemaCheckResult CheckReporting(byte[] xml, XmlInputLimits inputLimits) => CheckReporting(xml, inputLimits, assessmentDate);

    /// <summary>Checks a reporting document using an independently supplied schema assessment date.</summary>
    public FrenchSchemaCheckResult CheckReporting(byte[] xml, XmlInputLimits inputLimits, DateOnly? assessmentDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(inputLimits);
        // This path identifies the report root, but does not detect a report
        // profile or process. Never silently ignore descriptor restrictions.
        if (DescriptorSha256 is null || rootName != "Report" || rootNamespace != "" || documentIdentifiers is not null || processIdentifiers is not null || !InPeriod(assessmentDate)) return Unbound();
        if (xml.Length > inputLimits.MaxBytes) return Check(xml, inputLimits);
        var snapshot = (byte[])xml.Clone();
        try
        {
            using var input = new MemoryStream(snapshot, writable: false);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = inputLimits.MaxCharacters });
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "Report" || reader.NamespaceURI != "")
                return Unbound();
        }
        catch (XmlException) { return Check(snapshot, inputLimits); }
        return Check(snapshot, inputLimits);
    }

    public FrenchSchemaCheckResult Check(byte[] xml) => Check(xml, new XmlInputLimits());

    /// <summary>Checks an exchange document with explicit bounded XML input limits.</summary>
    public FrenchSchemaCheckResult Check(byte[] xml, XmlInputLimits inputLimits)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(inputLimits);
        if (inputLimits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || inputLimits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes ||
            inputLimits.MaxNodes is < 1 or > XmlInputLimits.HardMaxNodes || inputLimits.MaxDepth is < 1 or > XmlInputLimits.HardMaxDepth)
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
                if (nodes > inputLimits.MaxNodes || reader.Depth > inputLimits.MaxDepth)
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
