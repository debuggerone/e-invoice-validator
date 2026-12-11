// Provides the command-line interface for invoice operations.

using System.Text.Json;
using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Batch;
using EInvoice.SDK.Provisioning;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;

static int Usage(int exitCode = 64)
{
    var output = exitCode == 0 ? Console.Out : Console.Error;
    output.WriteLine("Usage:");
    output.WriteLine("  einvoice inspect <invoice.xml>");
    output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml>");
    output.WriteLine("  einvoice issue-xml <rule-package-root> <rule-version> <invoice.json|-> <output.xml|->");
    output.WriteLine("  einvoice issue-pdf <rule-package-root> <rule-version> <invoice.json|-> <output.pdf|-> <profile> <icc> <font> <qpdf> <verapdf> <work-directory> [--culture=NAME] [--design=Classic|Modern|Compact]");
    output.WriteLine("  einvoice issue-existing-pdf <rule-package-root> <rule-version> <invoice.json|-> <source.pdf> <output.pdf|-> <profile> <icc> <ghostscript> <qpdf> <verapdf> <pdftotext> <work-directory>");
    output.WriteLine("  einvoice embed-pdf <rule-package-root> <rule-version> <invoice.json|-> <template.pdf> <output.pdf|-> <profile> <qpdf> <verapdf> <work-directory>");
    output.WriteLine("  einvoice issue-xml-batch <rule-package-root> <rule-version> <batch.json|-> <output.json|->");
    output.WriteLine("  einvoice compare-pdf <invoice.pdf|-> <culture> <qpdf> <verapdf> <pdftotext> <work-directory> [3a|3b|3u] [factur-x|germany]");
    output.WriteLine("  einvoice extract-pdf <invoice.pdf|-> <invoice.xml|-> <qpdf> <verapdf> <work-directory> [3a|3b|3u] [factur-x|germany]");
    output.WriteLine("  einvoice doctor <rule-package-root>");
    output.WriteLine("  einvoice provision-offline <bundle.zip> <sha256> <new-destination>");
    output.WriteLine("  einvoice offline <installed-assets> <profile-relative-path> <work-directory> <command> [arguments...]");
    output.WriteLine("  einvoice compare-rules <old-package-root> <new-package-root> [--human] <invoice.xml> [more invoices...]");
    output.WriteLine("  einvoice validate-signed <rule-package-root> <rule-version> <invoice.xml> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice france-cdar-1.5-check <message.xml> <--public-platform|--other-recipient>");
    output.WriteLine("  einvoice france-cdar-reporting-periods <message.xml> <periods.json>");
    output.WriteLine("  einvoice france-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
    output.WriteLine("  einvoice france-invoice-1.5-amounts <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity-key <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-extensions <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-dates <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-notes <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-text-limits <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-credit-reference <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-group-structure <invoice.xml>");
    output.WriteLine("  einvoice france-bidirectional-1.5-view <invoice.xml> [--group-gross=PATH]");
    output.WriteLine("  einvoice france-invoice-1.5-check <invoice.xml> <--b2c-international|--other-processing> [--seller-listed|--seller-not-listed]");
    output.WriteLine("  einvoice france-multiseller-1.5-check <invoice.xml> [--group-gross=PATH]");
    output.WriteLine("  einvoice france-chorus-pro-1.5-check <invoice.xml> <--directory-listed|--directory-not-listed|--directory-unknown>");
    output.WriteLine("  einvoice france-1.5-invoice <package> <invoice.xml> <--b2c-international|--other-processing> [--b2b|--not-b2b] [--expect-statuses|--no-statuses] [--seller-siren-active|--seller-siren-inactive] [--buyer-siren-active|--buyer-siren-inactive] [--seller-listed|--seller-not-listed] [--seller-franchise|--seller-not-franchise] [--chorus-pro [--buyer-listed|--buyer-not-listed] [--chorus-buyer-siren=SIREN]] [--codelists=PATH --codelists-sha256=SHA256] [--group-gross=PATH] [--note-meanings=PATH] [--required-note-content=PATH] [--business-context=PATH] [--delivery-sirens=PATH] [--invoice-date=YYYY-MM-DD] [--validation-date=YYYY-MM-DD] [--duplicate|--not-duplicate]");
    output.WriteLine("  einvoice france-1.5-cdar <historical-package> <message.xml> <--public-platform|--other-recipient> [--file=NAME] [--sbdh=ID] [--seller-id=ID|--seller-ids=PATH] [--invoice-dates=PATH] [--reporting-periods=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--rejected-emission|--rejected-reception]");
    output.WriteLine("  einvoice france-schema-check <schema-package> <descriptor-sha256> <document.xml>");
    output.WriteLine("  einvoice france-codelist-check <descriptor.json> <descriptor-sha256> <document.xml> [--rejected-emission|--rejected-reception]");
    output.WriteLine("  einvoice rules-sign <rule-package-root> <private-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-verify <rule-package-root> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-init-state <scope> <new-journal-file>");
    return exitCode;
}

static byte[] ReadInput(string path)
{
    const int limit = 40_000_000;
    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (input.Length > limit)
        throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    var bytes = new byte[checked((int)input.Length)];
    int filled = 0, read;
    while (filled < bytes.Length && (read = input.Read(bytes, filled, bytes.Length - filled)) != 0)
        filled += read;
    if (filled < bytes.Length)
    {
        Array.Resize(ref bytes, filled);
        return bytes;
    }
    int next = input.ReadByte();
    if (next < 0)
        return bytes;
    if (bytes.Length == limit)
        throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    using var output = new MemoryStream();
    output.Write(bytes);
    output.WriteByte((byte)next);
    var buffer = new byte[65536];
    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
    {
        if (output.Length + read > limit)
            throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
        output.Write(buffer, 0, read);
    }
    return output.ToArray();
}

static async Task<byte[]> ReadStandardInputAsync(int maximum)
{
    var configured = Environment.GetEnvironmentVariable("EINVOICE_STDIN_TIMEOUT_SECONDS");
    var seconds = 30;
    if (configured is not null && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 1 or > 300))
        throw new InvalidDataException("EINVOICE_STDIN_TIMEOUT_SECONDS must be between 1 and 300.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
    using var input = Console.OpenStandardInput();
    using var buffer = new MemoryStream();
    var chunk = new byte[65536];
    int count;
    while ((count = await input.ReadAsync(chunk.AsMemory(), deadline.Token).AsTask().WaitAsync(deadline.Token)) != 0)
    {
        if (buffer.Length + count > maximum) throw new InvalidDataException("Input exceeds its byte limit.");
        buffer.Write(chunk, 0, count);
    }
    return buffer.ToArray();
}

static IReadOnlyDictionary<string, string> ReadGroupGross(string path, string description = "Group gross")
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException(description + " context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException(description + " context must be a JSON object.");
    var values = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (values.Count >= 10_000 || entry.Value.ValueKind != JsonValueKind.String ||
            !values.TryAdd(entry.Name, entry.Value.GetString()!))
            throw new InvalidDataException("Invalid or duplicate " + description + " context entry.");
    }
    return values;
}

static IReadOnlyDictionary<string, FrenchReportingPeriod15> ReadReportingPeriods(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Reporting period context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Reporting periods must be a JSON object.");
    var periods = new Dictionary<string, FrenchReportingPeriod15>(StringComparer.Ordinal);
    foreach (var item in document.RootElement.EnumerateObject())
    {
        if (periods.Count >= 10_000 || item.Name.Length is 0 or > 256 || item.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid reporting period entry.");
        string? startText = null, endText = null;
        foreach (var field in item.Value.EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Invalid reporting period date.");
            if (field.NameEquals("start") && startText is null) startText = field.Value.GetString();
            else if (field.NameEquals("end") && endText is null) endText = field.Value.GetString();
            else throw new InvalidDataException("Unknown or duplicate reporting period field.");
        }
        if (!DateOnly.TryParseExact(startText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !DateOnly.TryParseExact(endText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || start > end ||
            !periods.TryAdd(item.Name, new(start, end)))
            throw new InvalidDataException("Invalid or duplicate reporting period.");
    }
    return periods;
}

static IReadOnlyDictionary<string, DateOnly> ReadInvoiceDates(string path)
{
    var values = ReadGroupGross(path, "Invoice date");
    var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
    foreach (var (identifier, text) in values)
    {
        if (identifier.Length is 0 or > 256 || !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new InvalidDataException("Invalid invoice-date context.");
        dates.Add(identifier, date);
    }
    return dates;
}

static IReadOnlyDictionary<int, FrenchNoteMeaning> ReadNoteMeanings(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Note classifications exceed their size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note classifications must be a JSON object.");
    var values = new Dictionary<int, FrenchNoteMeaning>();
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (values.Count >= 10_000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            index < 0 || entry.Value.ValueKind != JsonValueKind.String ||
            !Enum.TryParse<FrenchNoteMeaning>(entry.Value.GetString(), false, out var meaning) ||
            !string.Equals(Enum.GetName(meaning), entry.Value.GetString(), StringComparison.Ordinal) || !values.TryAdd(index, meaning))
            throw new InvalidDataException("Invalid or duplicate note classification.");
    }
    return values;
}

static IReadOnlyDictionary<string, bool> ReadRequiredNoteContent(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 10_000) throw new InvalidDataException("Note-content evidence exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note-content evidence must be a JSON object.");
    var values = new Dictionary<string, bool>(StringComparer.Ordinal);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (entry.Name is not ("PMT" or "PMD" or "AAB") || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !values.TryAdd(entry.Name, entry.Value.GetBoolean()))
            throw new InvalidDataException("Invalid or duplicate note-content evidence.");
    }
    return values;
}

static FrenchBusinessContext15Evidence ReadFrenchBusinessContext(string path, byte[] invoice)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Business context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
    static Dictionary<string, JsonElement> Fields(JsonElement item, params string[] allowed)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Business context must contain objects.");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in item.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal) || !result.TryAdd(property.Name, property.Value))
                throw new InvalidDataException("Unknown or duplicate business context field.");
        return result;
    }
    static string? OptionalString(Dictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
        if (item.ValueKind != JsonValueKind.String || item.GetString()!.Length > 1024) throw new InvalidDataException("Invalid business context text.");
        return item.GetString();
    }
    static bool? OptionalBool(Dictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
        return item.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new InvalidDataException("Invalid business context flag.") };
    }
    static bool RequiredBool(Dictionary<string, JsonElement> fields, string name) =>
        OptionalBool(fields, name) ?? throw new InvalidDataException("A required business context flag is missing.");
    var fields = Fields(document.RootElement, "validationDate", "invoiceType", "isGoodsSupply", "deliveryAddressDiffers",
        "deliveryAddressLine1", "deliveryCity", "deliveryPostalCode", "deliveryCountry", "depositDateKnownAndDifferent",
        "hasPaymentDueDate", "deliveryDateKnownAndDifferent", "hasDeliveryDateOrPeriod", "lineSellers");
    if (!DateOnly.TryParseExact(OptionalString(fields, "validationDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        throw new InvalidDataException("Invalid business context date.");
    var lines = new List<FrenchBusinessLineSeller15>();
    if (fields.TryGetValue("lineSellers", out var sellers))
    {
        if (sellers.ValueKind != JsonValueKind.Array || sellers.GetArrayLength() > 10_000)
            throw new InvalidDataException("Invalid business context line sellers.");
        foreach (var item in sellers.EnumerateArray())
        {
            var line = Fields(item, "lineId", "billingProcess", "isGroupWithoutParent", "sellerHasVatNumber", "hasLineVatNumber");
            var lineId = OptionalString(line, "lineId");
            if (string.IsNullOrWhiteSpace(lineId)) throw new InvalidDataException("A group seller line ID is required.");
            lines.Add(new(OptionalString(line, "billingProcess"), RequiredBool(line, "isGroupWithoutParent"),
                OptionalBool(line, "sellerHasVatNumber"), RequiredBool(line, "hasLineVatNumber")) { LineId = lineId });
        }
    }
    var hasPaymentDate = OptionalBool(fields, "hasPaymentDueDate") ?? FrenchInvoiceContext15.HasPaymentDueDate(invoice)
        ?? throw new InvalidDataException("The invoice payment date presence could not be established.");
    var hasDeliveryDate = OptionalBool(fields, "hasDeliveryDateOrPeriod") ?? FrenchInvoiceContext15.HasDeliveryDateOrPeriod(invoice)
        ?? throw new InvalidDataException("The invoice delivery date presence could not be established.");
    return new(date, OptionalString(fields, "invoiceType"), OptionalBool(fields, "isGoodsSupply"), OptionalBool(fields, "deliveryAddressDiffers"),
        OptionalString(fields, "deliveryAddressLine1"), OptionalString(fields, "deliveryCity"), OptionalString(fields, "deliveryPostalCode"),
        OptionalString(fields, "deliveryCountry"), OptionalBool(fields, "depositDateKnownAndDifferent"), hasPaymentDate,
        OptionalBool(fields, "deliveryDateKnownAndDifferent"), hasDeliveryDate, lines);
}

static async Task WriteOutputAsync(string path, byte[] content)
{
    var destination = Path.GetFullPath(path);
    var directory = Path.GetDirectoryName(destination)!;
    var temporary = Path.Combine(directory, ".einvoice-" + Guid.NewGuid().ToString("N") + ".tmp");
    try
    {
        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await stream.WriteAsync(content);
            await stream.FlushAsync();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite: true);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
}

static string SafeText(string? value) => new((value ?? "-").Select(c => char.IsControl(c) ? ' ' : c).ToArray());
static string? ValidationWorker()
{
    var configured = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER");
    if (configured is not null) return configured;
    var name = OperatingSystem.IsWindows() ? "EInvoice.Validation.Worker.exe" : "EInvoice.Validation.Worker";
    var bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "worker", name));
    return File.Exists(bundled) ? bundled : null;
}
static bool ConfiguredFile(string name)
{
    var path = Environment.GetEnvironmentVariable(name);
    return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
}
static bool ConfiguredDirectory(string name)
{
    var path = Environment.GetEnvironmentVariable(name);
    return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path);
}
static (string? PublicKey, string? Signature) IssuanceTrust(string packageRoot)
{
    var publicKeyPath = Environment.GetEnvironmentVariable("EINVOICE_RULE_PUBLIC_KEY_PATH");
    var signaturePath = Environment.GetEnvironmentVariable("EINVOICE_RULE_SIGNATURE_PATH");
    if (publicKeyPath is null && signaturePath is null) return (null, null);
    if (string.IsNullOrWhiteSpace(publicKeyPath) || string.IsNullOrWhiteSpace(signaturePath) ||
        !Path.IsPathFullyQualified(publicKeyPath) || !Path.IsPathFullyQualified(signaturePath))
        throw new InvalidDataException("Both absolute rule public key and signature paths are required.");
    var relative = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(publicKeyPath));
    if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidDataException("The rule trust key must be outside the package directory.");
    var pem = new System.Text.UTF8Encoding(false, true).GetString(SignedRuleTrust.ReadProtectedFile(publicKeyPath, 16384));
    if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new InvalidDataException("Expected a public key PEM.");
    using var key = RSA.Create();
    key.ImportFromPem(pem);
    if (key.KeySize < 2048) throw new InvalidDataException("The rule trust key is too small.");
    var proof = SignedRuleTrust.ReadProtectedFile(signaturePath, 8192);
    return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(proof));
}
static LoadedRulePackage LoadOfflinePackage(string packageRoot)
{
    var trust = IssuanceTrust(packageRoot);
    if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
        throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
    return trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(packageRoot) :
        new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(packageRoot);
}
static (SharedIssuanceContext Context, ActiveRuleSnapshot? Active) CliSharedCapture(string packageRoot, string version)
{
    var trust = IssuanceTrust(packageRoot);
    var key = trust.PublicKey is null ? null : Convert.FromBase64String(trust.PublicKey);
    return CliSharedRules.Capture(packageRoot, version, key, trust.Signature is null ? null : Convert.FromBase64String(trust.Signature));
}
static SharedIssuanceContext CliSharedContext(string packageRoot, string version) => CliSharedCapture(packageRoot, version).Context;
static HybridInvoicePresentation CliPresentation(string[] args)
{
    string? culture = null, design = null;
    foreach (var option in args.Skip(11))
    {
        if (option.StartsWith("--culture=", StringComparison.Ordinal) && culture is null) culture = option[10..];
        else if (option.StartsWith("--design=", StringComparison.Ordinal) && design is null) design = option[9..];
        else throw new ArgumentException("Unknown or duplicate presentation option.");
    }
    return HybridInvoicePresentation.Resolve(culture, design);
}
static IsolatedValidator IssuanceValidator(string worker, string packageRoot, SharedIssuanceContext? context = null)
{
    var trust = IssuanceTrust(packageRoot);
    if (context is not null)
    {
        var keyHash = trust.PublicKey is null ? "unsigned" : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(trust.PublicKey))).ToLowerInvariant();
        if (context.TrustKeySha256 != keyHash) throw new InvalidOperationException("Shared rule trust changed.");
    }
    return new IsolatedValidator(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
    { RuleTrustPublicKey = trust.PublicKey, RuleTrustSignature = trust.Signature,
      ExpectedManifestSha256 = context?.ManifestSha256, ExpectedEngineIdentity = context?.EngineIdentity });
}
static async Task<Result> CliValidateIssuanceAsync(string worker, string packageRoot, string version, byte[] xml,
    SharedIssuanceContext? context, CancellationToken token = default)
{
    if (context is not null && context.ActivationAuthorizationSha256.Length != 0)
    {
        var captured = CliSharedCapture(packageRoot, version);
        if (captured.Context != context || captured.Active is null) throw new InvalidOperationException("Shared activation changed.");
        var pinned = captured.Active.CreateIsolated(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
        { ExpectedManifestSha256 = context.ManifestSha256, ExpectedEngineIdentity = context.EngineIdentity });
        return await pinned.ValidateAsync(xml, token);
    }
    return await IssuanceValidator(worker, packageRoot, context).ValidateAsync(xml, Path.GetFullPath(packageRoot), version, token);
}
static string Outcome(Result result) => result.Outcome;
static int ValidationExit(Result result) => result.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };

if (args.Length > 0 && args[0] == CliIsolation.WorkerFlag)
{
    if (Environment.GetEnvironmentVariable("EINVOICE_CLI_WORKER") != "1") return 64;
    args = args[1..];
}
else if (CliIsolation.Applies(args))
    return await CliIsolation.RunAsync(args);

try
{
    if (args.Length > 0 && args[0] == "offline") args = CliOffline.Resolve(args, LoadOfflinePackage);
    if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
        return Usage(0);
    if (args.Length == 4 && args[0] == "provision-offline")
    {
        var installed = OfflineAssetInstaller.Install(args[1], args[2], args[3]);
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "installed", destination = installed.Destination, fileCount = installed.FileCount, rulePackages = installed.RulePackages }));
        return 0;
    }
    if (args.Length == 2 && args[0] == "doctor")
    {
        var trust = IssuanceTrust(args[1]);
        if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
            throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
        var package = trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(args[1]) :
            new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(args[1]);
        var sdk = new EInvoiceSdk(package.Registry);
        var activated = CliSharedRules.ActivationConfigured();
        var active = activated ? CliSharedCapture(args[1], package.Version).Active ??
            throw new InvalidOperationException("The active rule authorization is unavailable.") : null;
        var profiles = active is null ? sdk.AvailableProfileRegistrations :
            new[] { new ProfileRuleRegistration(active.Authorization.Profile, active.Authorization.Version, false) };
        var worker = ValidationWorker();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            jsonContractVersions = new[] { "1" },
            xmlSyntaxes = new[] { "UblInvoice", "UblCreditNote", "CrossIndustryInvoice" },
            profiles = profiles.Select(p => new { syntax = p.Identity.Syntax.ToString(), specificationId = p.Identity.SpecificationId,
                processId = p.Identity.ProcessId, version = p.Version, ignoreProcessId = p.IgnoreProcessId }),
            profileSnapshot = active is null ? "startup" : "authorized-active",
            ruleManifestSha256 = active?.Authorization.ManifestSha256,
            ruleActivationSequence = active?.Authorization.Sequence,
            validationWorkerConfigured = !string.IsNullOrWhiteSpace(worker) && Path.IsPathFullyQualified(worker) && File.Exists(worker),
            signedRuleTrustConfigured = trust.PublicKey is not null,
            activationAuthorized = activated,
            hybridIssuanceRequiresCallerAssets = true,
            existingPdfConversionRequiresCallerTools = true,
            existingPdfEmbeddingRequiresCallerTools = true,
            pdfA3Levels = sdk.GetCapabilities().PdfA3Levels,
            hybridJurisdictions = sdk.GetCapabilities().HybridJurisdictions,
            pdfTools = new
            {
                qpdf = ConfiguredFile("EINVOICE_QPDF_PATH"),
                veraPdf = ConfiguredFile("EINVOICE_VERAPDF_PATH"),
                ghostscript = ConfiguredFile("EINVOICE_GHOSTSCRIPT_PATH"),
                pdfText = ConfiguredFile("EINVOICE_PDFTOTEXT_PATH"),
                icc = ConfiguredFile("EINVOICE_HYBRID_ICC_PATH"),
                font = ConfiguredFile("EINVOICE_HYBRID_FONT_PATH"),
                workDirectory = ConfiguredDirectory("EINVOICE_HYBRID_WORK_PATH")
            },
            probesExecuted = false,
            batchXmlIssuance = true,
            sharedIdempotencyAvailable = true,
            offlineAssetProvisioning = true,
            offlineRuntimeProfiles = true,
            supervisedErpCommands = true,
            transport = Array.Empty<string>()
        }));
        return 0;
    }
    if (args.Length is >= 7 and <= 9 && args[0] == "compare-pdf")
    {
        if (args.Skip(3).Take(4).Any(path => !Path.IsPathFullyQualified(path))) throw new ArgumentException("Tool and work paths must be absolute.");
        var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 8 ? args[7] : null, args.Length >= 9 ? args[8] : null);
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(args[3], Path.Combine(args[6], "qpdf")),
            new VeraPdfValidator(args[4], Path.Combine(args[6], "verapdf"), level: selection.Level), null, selection.Jurisdiction);
        var extractor = new PdftotextInvoiceExtractor(args[5], Path.Combine(args[6], "pdf-text"), CultureInfo.GetCultureInfo(args[2]));
        var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
        var comparison = new HybridInvoiceComparer(reader, extractor).Compare(input);
        Console.WriteLine(JsonSerializer.Serialize(comparison));
        return comparison.HasDifferences ? 2 : comparison.HasInconclusiveFields || comparison.Fields.Count == 0 ? 3 : 0;
    }
    if (args.Length is >= 6 and <= 8 && args[0] == "extract-pdf")
    {
        if (!Path.IsPathFullyQualified(args[3]) || !Path.IsPathFullyQualified(args[4]) || !Path.IsPathFullyQualified(args[5]))
            throw new ArgumentException("Tool and work paths must be absolute.");
        var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 7 ? args[6] : null, args.Length >= 8 ? args[7] : null);
        var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(args[3], Path.Combine(args[5], "qpdf")),
            new VeraPdfValidator(args[4], Path.Combine(args[5], "verapdf"), level: selection.Level), null, selection.Jurisdiction);
        var extracted = reader.Read(input);
        if (!extracted.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", extracted.Issues, extracted.PdfA }));
            return 3;
        }
        if (args[2] == "-") await Console.OpenStandardOutput().WriteAsync(extracted.Xml!);
        else await WriteOutputAsync(args[2], extracted.Xml!);
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "valid" }));
        return 0;
    }
    if (args.Length == 5 && args[0] == "issue-xml-batch")
    {
        var batch = args[3] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[3]);
        var shared = CliIdempotency.SharedEnabled();
        var activated = CliSharedRules.ActivationConfigured();
        if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
            throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
        var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
        var fingerprint = shared ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml-batch", [], batch) : CliIdempotency.Fingerprint(args, 4, batch);
        var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
        {
            var worker = ValidationWorker();
            if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
                throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
            var validator = context?.ActivationAuthorizationSha256.Length > 0 ? null : IssuanceValidator(worker, args[1], context);
            var results = await JsonInvoiceBatch.IssueAsync(batch, (xml, token) => validator is null
                ? CliValidateIssuanceAsync(worker, args[1], args[2], xml, context, token)
                : validator.ValidateAsync(xml, Path.GetFullPath(args[1]), args[2], token));
            var output = JsonSerializer.SerializeToUtf8Bytes(new { documents = results }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var outcome = results.Any(x => x.Outcome == "incomplete") ? "incomplete" : results.Any(x => x.Outcome == "rejected") ? "rejected" : "valid";
            return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome, count = results.Count }), outcome == "valid" ? 0 : outcome == "rejected" ? 2 : 3);
        }, cachePartialBatch: true, shared: shared, checkContext: shared ? () =>
        {
            if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
        } : null);
        if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
            throw new InvalidOperationException("The active validation authorization changed.");
        if (args[4] == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output!);
        else await WriteOutputAsync(args[4], issued.Output!);
        Console.Error.WriteLine(issued.Diagnostic);
        return issued.ExitCode;
    }
    if ((args.Length == 5 && args[0] == "issue-xml") || (args.Length is >= 11 and <= 13 && args[0] == "issue-pdf") ||
        (args.Length == 13 && args[0] == "issue-existing-pdf") || (args.Length == 10 && args[0] == "embed-pdf"))
    {
        var json = args[3] == "-" ? await ReadStandardInputAsync(InvoiceJson.MaximumBytes) : ReadInput(args[3]);
        byte[]? sourcePdf = args[0] is "issue-existing-pdf" or "embed-pdf" ? ReadInput(args[4]) : null;
        byte[]? icc = args[0] == "issue-pdf" ? ReadInput(args[6]) : args[0] == "issue-existing-pdf" ? ReadInput(args[7]) : null;
        byte[]? font = args[0] == "issue-pdf" ? ReadInput(args[7]) : null;
        var outputPath = args[0] is "issue-existing-pdf" or "embed-pdf" ? args[5] : args[4];
        var outputIndex = args[0] is "issue-existing-pdf" or "embed-pdf" ? 5 : 4;
        var assets = new[] { sourcePdf, icc, font }.OfType<byte[]>().ToArray();
        var shared = CliIdempotency.SharedEnabled();
        var activated = CliSharedRules.ActivationConfigured();
        if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
            throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
        var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
        byte[] fingerprint;
        if (!shared) fingerprint = CliIdempotency.Fingerprint(args, outputIndex, json, assets);
        else if (args[0] == "issue-xml") fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml", [], json);
        else if (args[0] == "issue-pdf")
        {
            var selection = CliPresentation(args);
            fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-pdf", [args[5], selection.Culture.Name, selection.Design.ToString()], json, icc!, font!);
        }
        else
        {
            if (sourcePdf is null || sourcePdf.Length is 0 or > 20_000_000) throw new InvalidDataException("Shared PDF input exceeds the HTTP envelope limit.");
            fingerprint = args[0] == "issue-existing-pdf"
                ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "convert"], json, sourcePdf, icc!)
                : SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "template"], json, sourcePdf);
        }
        var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
        {
        var worker = ValidationWorker();
        if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
            throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
        var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(json));
        var result = await CliValidateIssuanceAsync(worker, args[1], args[2], xml, context);
        if (!result.IsValid)
        {
            return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), ValidationExit(result));
        }
        byte[] output = xml;
        if (args[0] == "issue-pdf")
        {
            var presentation = CliPresentation(args);
            if (!Path.IsPathFullyQualified(args[8]) || !Path.IsPathFullyQualified(args[9]) || !Path.IsPathFullyQualified(args[10]))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var qpdfWork = Path.Combine(args[10], "qpdf");
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[8], qpdfWork), new QpdfHybridBackend(args[8], qpdfWork),
                new VeraPdfValidator(args[9], Path.Combine(args[10], "verapdf")),
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var generated = InvoiceIssuer.IssueValidated(xml, result, new HybridInvoiceGenerator(writer), args[5], icc!, font!,
                presentation.Culture, presentation.Design);
            if (!generated.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
            }
            output = generated.Pdf!;
        }
        if (args[0] == "issue-existing-pdf")
        {
            if (args.Skip(8).Any(path => !Path.IsPathFullyQualified(path)))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var work = Path.Combine(args[12], "qpdf");
            var pdfA = new VeraPdfValidator(args[10], Path.Combine(args[12], "verapdf"));
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[9], work), new QpdfHybridBackend(args[9], work), pdfA,
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var converter = new GhostscriptPdfA3Converter(args[8], args[9], args[11], Path.Combine(args[12], "convert"), icc!, pdfA);
            var generated = new ExistingPdfHybridIssuer(converter, writer).Issue(sourcePdf!, xml, args[6]);
            if (!generated.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
            }
            output = generated.Pdf!;
        }
        if (args[0] == "embed-pdf")
        {
            if (args.Skip(7).Any(path => !Path.IsPathFullyQualified(path)))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var work = Path.Combine(args[9], "qpdf");
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[7], work), new QpdfHybridBackend(args[7], work),
                new VeraPdfValidator(args[8], Path.Combine(args[9], "verapdf")),
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var embedded = writer.Write(sourcePdf!, xml, args[6]);
            if (!embedded.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", embedded.Issues }), 3);
            }
            output = embedded.Pdf!;
        }
        return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), 0);
        }, shared: shared, checkContext: shared ? () =>
        {
            if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
        } : null);
        if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
            throw new InvalidOperationException("The active validation authorization changed.");
        if (issued.Output is not null)
        {
            if (outputPath == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output);
            else await WriteOutputAsync(outputPath, issued.Output);
        }
        Console.Error.WriteLine(issued.Diagnostic);
        return issued.ExitCode;
    }
    if (args.Length == 2 && args[0] == "france-invoice-1.5-identity-key")
    {
        var identity = FrenchInvoiceContext15.ReadIdentity(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "duplicate-lookup-identity-only", identity }));
        return identity is null ? 3 : 0;
    }
    if (args.Length == 2 && args[0] == "france-invoice-1.5-extensions")
    {
        var extensions = French15ExtendedReader.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-french-extensions-only", extensions }));
        return 0;
    }
    if (args.Length == 3 && args[0] == "france-cdar-reporting-periods")
    {
        var result = FrenchCdar15Supplement.CheckReportingPeriods(ReadInput(args[1]), ReadReportingPeriods(args[2]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "reporting-period-context-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-reporting-1.5-check")
    {
        DateOnly? controlDate = null;
        if (args.Length == 3)
        {
            if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)) return Usage();
            controlDate = parsedDate;
        }
        var xml = ReadInput(args[1]);
        var result = FrenchReporting15Supplement.CheckXml(xml);
        var timing = controlDate is null ? null : FrenchReporting15Supplement.CheckXmlTiming(xml, controlDate.Value);
        var complete = result.Complete && (timing?.Complete ?? true);
        var issues = result.Issues.Concat(timing?.Issues ?? []).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { scope = controlDate is null ? "selected-reporting-fields-only" : "selected-reporting-fields-and-timing", Complete = complete, Issues = issues }));
        return !complete ? 3 : issues.Length > 0 ? 2 : 0;
    }
    if (args.Length == 4 && args[0] == "france-schema-check")
    {
        var definition = ReadInput(Path.Combine(args[1], "schema-definition.json"));
        var validator = FrenchExchangeSchemaValidator.Load(args[1], definition, args[2]);
        var result = validator.Check(ReadInput(args[3]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "schema-only", result.Complete, result.SchemaConformant, result.Issues }));
        return !result.Complete ? 3 : result.SchemaConformant ? 0 : 2;
    }
    if ((args.Length is 4 or 5) && args[0] == "france-codelist-check")
    {
        if (args.Length == 5 && args[4] is not ("--rejected-emission" or "--rejected-reception")) return Usage();
        bool? rejectedAtEmission = args.Length == 4 ? null : args[4] == "--rejected-emission";
        var lists = French15CodeLists.Load(ReadInput(args[1]), args[2]);
        var result = French15CodeListChecks.Check(ReadInput(args[3]), lists, rejectedAtEmission);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-codelists-only", result.Complete, result.DescriptorSha256, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is >= 4 and <= 23) && args[0] == "france-1.5-invoice" &&
        (args[3] is "--b2c-international" or "--other-processing"))
    {
        bool? listed = null;
        bool? buyerListed = null;
        bool? franchise = null;
        bool? b2b = null;
        bool? expectsStatuses = null;
        bool? sellerSirenActive = null, buyerSirenActive = null;
        bool? duplicate = null;
        DateOnly? invoiceDate = null, validationDate = null;
        var chorus = false;
        string? codeListPath = null, codeListHash = null, groupGrossPath = null, noteMeaningsPath = null, businessContextPath = null, deliverySirensPath = null, noteContentPath = null, chorusBuyerSiren = null;
        foreach (var option in args.Skip(4))
        {
            if (option is "--seller-listed" or "--seller-not-listed")
            {
                if (listed is not null) return Usage();
                listed = option == "--seller-listed";
            }
            else if (option == "--chorus-pro" && !chorus) chorus = true;
            else if (option is "--b2b" or "--not-b2b")
            {
                if (b2b is not null) return Usage();
                b2b = option == "--b2b";
            }
            else if (option is "--expect-statuses" or "--no-statuses")
            {
                if (expectsStatuses is not null) return Usage();
                expectsStatuses = option == "--expect-statuses";
            }
            else if (option is "--seller-siren-active" or "--seller-siren-inactive")
            {
                if (sellerSirenActive is not null) return Usage();
                sellerSirenActive = option == "--seller-siren-active";
            }
            else if (option is "--buyer-siren-active" or "--buyer-siren-inactive")
            {
                if (buyerSirenActive is not null) return Usage();
                buyerSirenActive = option == "--buyer-siren-active";
            }
            else if (option is "--buyer-listed" or "--buyer-not-listed")
            {
                if (buyerListed is not null) return Usage();
                buyerListed = option == "--buyer-listed";
            }
            else if (option is "--seller-franchise" or "--seller-not-franchise")
            {
                if (franchise is not null) return Usage();
                franchise = option == "--seller-franchise";
            }
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
            else if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && groupGrossPath is null) groupGrossPath = option[14..];
            else if (option.StartsWith("--note-meanings=", StringComparison.Ordinal) && noteMeaningsPath is null) noteMeaningsPath = option[16..];
            else if (option.StartsWith("--required-note-content=", StringComparison.Ordinal) && noteContentPath is null) noteContentPath = option[24..];
            else if (option.StartsWith("--chorus-buyer-siren=", StringComparison.Ordinal) && chorusBuyerSiren is null) chorusBuyerSiren = option["--chorus-buyer-siren=".Length..];
            else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessContextPath is null) businessContextPath = option[19..];
            else if (option.StartsWith("--delivery-sirens=", StringComparison.Ordinal) && deliverySirensPath is null) deliverySirensPath = option[18..];
            else if (option.StartsWith("--invoice-date=", StringComparison.Ordinal) && invoiceDate is null &&
                     DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedInvoiceDate)) invoiceDate = parsedInvoiceDate;
            else if (option.StartsWith("--validation-date=", StringComparison.Ordinal) && validationDate is null &&
                     DateOnly.TryParseExact(option[18..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedValidationDate)) validationDate = parsedValidationDate;
            else if (option is "--duplicate" or "--not-duplicate")
            {
                if (duplicate is not null) return Usage();
                duplicate = option == "--duplicate";
            }
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null) || ((buyerListed is not null || chorusBuyerSiren is not null) && !chorus) || (b2b == true && args[3] == "--b2c-international")) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var validator = new French15CompositeValidator(PortableRulePackage.LoadWithIdentity(args[1]));
        var invoiceContext = invoiceDate is null && validationDate is null && duplicate is null ? null : new FrenchInvoiceContext15Evidence(invoiceDate, validationDate, duplicate);
        var invoiceBytes = ReadInput(args[2]);
        var result = validator.CheckInvoice(invoiceBytes, args[3] == "--b2c-international", listed, codeLists, chorus, buyerListed,
            context: invoiceContext, sellerInFranchise: franchise, businessContext: businessContextPath is null ? null : ReadFrenchBusinessContext(businessContextPath, invoiceBytes),
            groupGrossAmounts: groupGrossPath is null ? null : ReadGroupGross(groupGrossPath),
            noteMeanings: noteMeaningsPath is null ? null : ReadNoteMeanings(noteMeaningsPath), processedAsB2B: b2b,
            expectsLifecycleStatuses: expectsStatuses, sellerDirectoryActive: sellerSirenActive, buyerDirectoryActive: buyerSirenActive,
            deliverySirens: deliverySirensPath is null ? null : ReadGroupGross(deliverySirensPath, "Delivery SIREN"),
            requiredNoteContent: noteContentPath is null ? null : ReadRequiredNoteContent(noteContentPath), chorusBuyerSiren: chorusBuyerSiren);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if ((args.Length is >= 4 and <= 13) && args[0] == "france-1.5-cdar" &&
        (args[3] is "--public-platform" or "--other-recipient"))
    {
        string? file = null, sbdh = null, sellerId = null, sellerIdsPath = null, invoiceDatesPath = null, codeListPath = null, codeListHash = null, periodsPath = null;
        bool? rejectedAtEmission = null;
        foreach (var option in args.Skip(4))
        {
            if (option.StartsWith("--file=", StringComparison.Ordinal) && file is null) file = option[7..];
            else if (option.StartsWith("--sbdh=", StringComparison.Ordinal) && sbdh is null) sbdh = option[7..];
            else if (option.StartsWith("--seller-id=", StringComparison.Ordinal) && sellerId is null) sellerId = option[12..];
            else if (option.StartsWith("--seller-ids=", StringComparison.Ordinal) && sellerIdsPath is null) sellerIdsPath = option[13..];
            else if (option.StartsWith("--invoice-dates=", StringComparison.Ordinal) && invoiceDatesPath is null) invoiceDatesPath = option[16..];
            else if (option.StartsWith("--reporting-periods=", StringComparison.Ordinal) && periodsPath is null) periodsPath = option[20..];
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
            else if (option is "--rejected-emission" or "--rejected-reception")
            {
                if (rejectedAtEmission is not null) return Usage();
                rejectedAtEmission = option == "--rejected-emission";
            }
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null) || (rejectedAtEmission is not null && codeListPath is null) || (sellerId is not null && sellerIdsPath is not null)) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var validator = new French15CompositeValidator(PortableRulePackage.LoadWithIdentity(args[1]));
        var periods = periodsPath is null ? null : ReadReportingPeriods(periodsPath);
        var result = validator.CheckCdar(ReadInput(args[2]), args[3] == "--public-platform", file, sbdh, sellerId, codeLists, rejectedAtEmission,
            invoiceDates: invoiceDatesPath is null ? null : ReadInvoiceDates(invoiceDatesPath),
            invoiceSellerIds: sellerIdsPath is null ? null : ReadGroupGross(sellerIdsPath, "Invoice seller"), reportingPeriods: periods);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length == 3 && args[0] == "france-cdar-1.5-check" && (args[2] is "--public-platform" or "--other-recipient"))
    {
        var result = FrenchCdar15Supplement.Check(ReadInput(args[1]), args[2] == "--public-platform");
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if (args.Length == 2 && args[0] == "france-invoice-1.5-amounts")
    {
        var result = FrenchInvoice15AmountSupplement.Check(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "mapped-en16931-amounts-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-bidirectional-1.5-view")
    {
        if (args.Length == 3 && !args[2].StartsWith("--group-gross=", StringComparison.Ordinal)) return Usage();
        var (selfBilled, inverse) = args.Length == 2
            ? FrenchBidirectional15CiiReader.Read(ReadInput(args[1]))
            : FrenchBidirectional15UblReader.Read(ReadInput(args[1]), ReadGroupGross(args[2][14..]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", SelfBilled = selfBilled, Inverse = inverse }));
        return 0;
    }
    if (args.Length == 2 && (args[0] is "france-invoice-1.5-identity" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure"))
    {
        var xml = ReadInput(args[1]);
        var result = args[0] switch
        {
            "france-invoice-1.5-identity" => FrenchInvoice15IdentitySupplement.Check(xml),
            "france-invoice-1.5-dates" => FrenchInvoice15DateSupplement.Check(xml),
            "france-invoice-1.5-text-limits" => FrenchInvoice15TextLimits.Check(xml),
            "france-invoice-1.5-credit-reference" => FrenchInvoice15CreditReference.Check(xml),
            "france-invoice-1.5-group-structure" => FrenchMultiSeller15Structure.Check(xml),
            _ => FrenchInvoice15NotesSupplement.Check(xml)
        };
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-multiseller-1.5-check")
    {
        if (args.Length == 3 && !args[2].StartsWith("--group-gross=", StringComparison.Ordinal)) return Usage();
        var result = FrenchMultiSeller15Supplement.Check(ReadInput(args[1]), args.Length == 3 ? ReadGroupGross(args[2][14..]) : null);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-multiseller-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 3 or 4) && args[0] == "france-invoice-1.5-check" &&
        (args[2] is "--b2c-international" or "--other-processing") &&
        (args.Length == 3 || (args[3] is "--seller-listed" or "--seller-not-listed")))
    {
        var xml = ReadInput(args[1]);
        var amount = FrenchInvoice15AmountSupplement.Check(xml);
        var business = FrenchInvoice15BusinessSupplement.Check(xml);
        var vat = FrenchVatRate15Supplement.Check(xml, args[2] == "--b2c-international");
        bool? listed = args.Length == 3 ? null : args[3] == "--seller-listed";
        var singleTaxable = FrenchSingleTaxableEntity15Supplement.Check(xml, listed);
        var complete = amount.Complete && business.Complete && vat.Complete && singleTaxable.Complete;
        var issues = amount.Issues.Concat(business.Issues).Concat(vat.Issues).Concat(singleTaxable.Issues).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", Complete = complete, Issues = issues }));
        return !complete ? 3 : issues.Length > 0 ? 2 : 0;
    }
    if (args.Length == 3 && args[0] == "france-chorus-pro-1.5-check" &&
        (args[2] is "--directory-listed" or "--directory-not-listed" or "--directory-unknown"))
    {
        bool? listed = args[2] switch { "--directory-listed" => true, "--directory-not-listed" => false, _ => null };
        var result = FrenchChorusPro15Supplement.Check(ReadInput(args[1]), listed);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Any(i => i.Severity == "error") ? 2 : 0;
    }
    if (args.Length == 3 && args[0] == "rules-init-state")
    {
        FileRuleActivationState.Initialize(Path.GetFullPath(args[2]), args[1]);
        Console.WriteLine("Rule activation state initialized.");
        return 0;
    }
    if (args.Length == 2 && args[0] == "inspect")
    {
        var result = InvoiceXml.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result.Document is null ? 2 : 0;
    }

    if ((args.Length == 4 || args.Length == 5) && args[0] == "convert")
    {
        if (!Enum.GetNames<InvoiceSyntax>().Contains(args[1], StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<InvoiceSyntax>(args[1], ignoreCase: true, out var syntax))
            return Usage();
        var allowLossy = args.Length == 5 && args[4] == "--allow-lossy";
        if (args.Length == 5 && !allowLossy)
            return Usage();
        var converted = EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2]), syntax, allowLossy);
        if (!converted.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new
            {
                converted.Losses,
                converted.Issues
            }, new JsonSerializerOptions { WriteIndented = true }));
            return 2;
        }
        await WriteOutputAsync(args[3], converted.Xml!);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            output = Path.GetFullPath(args[3]),
            converted.Losses
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    if (args.Length == 4 && args[0] == "rules-sign")
    {
        var privatePath = Path.GetFullPath(args[2]);
        var outputPath = Path.GetFullPath(args[3]);
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var packagePrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1])) + Path.DirectorySeparatorChar;
        if (outputPath.Equals(privatePath, pathComparison) || outputPath.StartsWith(packagePrefix, pathComparison))
            throw new InvalidDataException("Signature output must be outside the package and distinct from the private key.");
        if (!File.Exists(privatePath))
            throw new FileNotFoundException("Private key file not found.", privatePath);
        if ((File.GetAttributes(privatePath) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Private key file must not be a symbolic link or reparse point.");
        using var key = RSA.Create();
        key.ImportFromPem(File.ReadAllText(privatePath));
        if (key.KeySize < 2048)
            throw new InvalidDataException("RSA key must be at least 2048 bits.");
        byte[] manifest;
        using (var stream = File.OpenRead(Path.Combine(args[1], "manifest.json")))
        {
            if (stream.Length > 16_000_000)
                throw new InvalidDataException("Manifest exceeds byte limit.");
            manifest = new byte[checked((int)stream.Length)];
            stream.ReadExactly(manifest);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Manifest changed while reading.");
        }
        var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        // Verify the exact signed manifest and every declared asset before emitting a signature.
        _ = PortableRulePackage.LoadSigned(args[1], key, signature);
        await WriteOutputAsync(args[3], signature);
        Console.WriteLine("Rule package signed.");
        return 0;
    }
    if (args.Length == 4 && args[0] == "rules-verify")
    {
        using var key = RSA.Create();
        var pem = File.ReadAllText(args[2]);
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a public key PEM.");
        key.ImportFromPem(pem);
        _ = PortableRulePackage.LoadSigned(args[1], key, File.ReadAllBytes(args[3]));
        Console.WriteLine("Rule package signature and assets verified.");
        return 0;
    }

    if (args.Length >= 4 && args[0] == "compare-rules")
    {
        var human = args[3] == "--human";
        var files = args.Skip(human ? 4 : 3).ToArray();
        if (files.Length is < 1 or > 1000)
            throw new ArgumentException("Between one and 1000 invoice paths are required per invocation.");
        var comparison = new RuleUpdateComparison(args[1], args[2]);
        var exit = 0;
        foreach (var path in files)
        {
            try
            {
                var compared = comparison.Compare(ReadInput(path));
                if (human)
                {
                    Console.WriteLine($"{SafeText(path)} [{compared.InvoiceSha256}]: {Outcome(compared.OldResult)} -> {Outcome(compared.NewResult)}");
                    Console.WriteLine($"  {SafeText(compared.OldPackage.Standard)} {SafeText(compared.OldPackage.Version)} ({compared.OldPackage.ManifestSha256}) -> {SafeText(compared.NewPackage.Version)} ({compared.NewPackage.ManifestSha256})");
                    Console.WriteLine($"  profile: {SafeText(compared.Profile?.SpecificationId)}; process: {SafeText(compared.Profile?.ProcessId)}");
                    if (compared.Findings is null) Console.WriteLine("  Finding comparison unavailable: at least one evaluation stopped early.");
                    else
                    {
                        foreach (var issue in compared.Findings.Added) Console.WriteLine($"  + {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                        foreach (var issue in compared.Findings.Removed) Console.WriteLine($"  - {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                        foreach (var change in compared.Findings.SeverityChanged) Console.WriteLine($"  ~ {SafeText(change.Before.Rule)} {SafeText(change.Before.Severity)} -> {SafeText(change.After.Severity)} {SafeText(change.After.Location)} {SafeText(change.After.Message)}");
                    }
                }
                else
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        input = path,
                        oldOutcome = Outcome(compared.OldResult),
                        newOutcome = Outcome(compared.NewResult),
                        comparison = compared
                    }));
                exit = Math.Max(exit, Math.Max(ValidationExit(compared.OldResult), ValidationExit(compared.NewResult)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (human) Console.WriteLine($"{SafeText(path)}: incomplete ({ex.GetType().Name})");
                else Console.WriteLine(JsonSerializer.Serialize(new { input = path, outcome = "incomplete", error = ex.GetType().Name }));
                exit = 3;
            }
        }
        return exit;
    }

    if (args.Length == 6 && args[0] == "validate-signed")
    {
        using var key = RSA.Create();
        var pem = File.ReadAllText(args[4]);
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a public key PEM.");
        key.ImportFromPem(pem);
        var sdk = EInvoiceSdk.FromSignedRulePackage(args[1], key, File.ReadAllBytes(args[5]));
        var invoice = ReadInput(args[3]);
        var result = sdk.Validate(invoice, args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Complete,
            result.IsValid,
            outcome = Outcome(result),
            result.Issues,
            guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null)
        }, new JsonSerializerOptions { WriteIndented = true }));
        return ValidationExit(result);
    }

    if (args.Length == 4 && args[0] == "validate")
    {
        var sdk = EInvoiceSdk.FromRulePackage(args[1]);
        var invoice = ReadInput(args[3]);
        var result = sdk.Validate(invoice, args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Complete,
            result.IsValid,
            outcome = Outcome(result),
            result.Issues,
            guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null)
        }, new JsonSerializerOptions { WriteIndented = true }));
        return ValidationExit(result);
    }

    return Usage();
}
catch (CliOfflineUsageException)
{
    return Usage();
}
catch (EInvoice.SDK.Persistence.IdempotencyConflictException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "rejected", error = "idempotency-conflict" }));
    return 2;
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is CryptographicException || ex is JsonException || ex is System.Xml.XmlException || ex is System.Xml.Schema.XmlSchemaException || (args.Length > 0 && (args[0] is "issue-xml" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or "issue-xml-batch" or "compare-pdf" or "extract-pdf" or "provision-offline" or "offline" or "doctor") && (ex is InvalidOperationException or OverflowException or NullReferenceException or OperationCanceledException)))
{
    if (args.Length > 0 && (args[0] is "issue-xml" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or "issue-xml-batch" or "compare-pdf" or "extract-pdf" or "provision-offline" or "offline" or "doctor"))
    {
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name, message = ex.Message }));
        return 3;
    }
    if (args.Length > 0 && (args[0] is "validate" or "validate-signed" or "compare-rules" or "france-cdar-1.5-check" or "france-cdar-reporting-periods" or "france-reporting-1.5-check" or "france-bidirectional-1.5-view" or "france-invoice-1.5-amounts" or "france-invoice-1.5-identity" or "france-invoice-1.5-identity-key" or "france-invoice-1.5-extensions" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure" or "france-invoice-1.5-check" or "france-multiseller-1.5-check" or "france-chorus-pro-1.5-check" or "france-1.5-invoice" or "france-1.5-cdar" or "france-schema-check" or "france-codelist-check"))
    {
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
        Console.Error.WriteLine(ex.Message);
        return 3;
    }
    Console.Error.WriteLine(ex.Message);
    return 2;
}
