// Configures the HTTP API, validation routes and service dependencies.

using EInvoice.SDK.RuleUpdates;
using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Edifact;
using System.Text.Json;
using EInvoice.Validation;
using EInvoice.SDK.Webhooks;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.Batch;
using EInvoice.SDK.Rendering;

var apiKey = Environment.GetEnvironmentVariable("EINVOICE_API_KEY");
var apiKeyFile = Environment.GetEnvironmentVariable("EINVOICE_API_KEY_FILE");
if (!string.IsNullOrEmpty(apiKeyFile))
{
    if (!string.IsNullOrEmpty(apiKey) || !Path.IsPathFullyQualified(apiKeyFile))
        throw new InvalidOperationException("Configure either an API key or an absolute API key file.");
    using var keyStream = new FileStream(apiKeyFile, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (keyStream.Length is < 1 or > 4096) throw new InvalidOperationException("Invalid API key file length.");
    using var keyReader = new StreamReader(keyStream, new UTF8Encoding(false, true));
    apiKey = keyReader.ReadToEnd().TrimEnd('\r', '\n');
}
var packageRoot = Environment.GetEnvironmentVariable("EINVOICE_RULE_PACKAGE_PATH");
var ruleVersion = Environment.GetEnvironmentVariable("EINVOICE_RULE_VERSION");
if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(packageRoot) || string.IsNullOrWhiteSpace(ruleVersion))
    throw new InvalidOperationException("EINVOICE_API_KEY or EINVOICE_API_KEY_FILE, EINVOICE_RULE_PACKAGE_PATH, and EINVOICE_RULE_VERSION must be configured.");

var mode = Environment.GetEnvironmentVariable("EINVOICE_TRUST_MODE") ?? "development";
if (mode is not ("production" or "development")) throw new InvalidOperationException("EINVOICE_TRUST_MODE must be production or development.");
var workerPath = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER");
var validationSizeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_VALIDATION_BYTES");
// Full French invoice intake is the default when validation is isolated.
// In-process deployments keep their smaller resource bound.
var validationInputBytes = string.IsNullOrWhiteSpace(workerPath) ? ApiLimits.MaxRequestBytes : XmlInputLimits.HardMaxBytes;
if (validationSizeSetting is not null && (!int.TryParse(validationSizeSetting, out validationInputBytes) || validationInputBytes is < 1 or > XmlInputLimits.HardMaxBytes))
    throw new InvalidOperationException("EINVOICE_MAX_VALIDATION_BYTES must be between 1 and 100000000.");
if (validationInputBytes > ApiLimits.MaxRequestBytes && string.IsNullOrWhiteSpace(workerPath))
    throw new InvalidOperationException("Large validation requests require an isolated validation worker.");
var validationInputLimits = validationInputBytes > ApiLimits.MaxRequestBytes
    ? new XmlInputLimits(validationInputBytes, validationInputBytes) { MaxNodes = XmlInputLimits.HardMaxNodes }
    : new XmlInputLimits(validationInputBytes, Math.Min(validationInputBytes, 20_000_000));
static int ReadModelSize(string name, int fallback, bool hasWorker)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (value is null) return fallback;
    if (!int.TryParse(value, out var limit) || limit is < 1 or > XmlInputLimits.HardMaxBytes)
        throw new InvalidOperationException(name + " must be between 1 and 100000000.");
    if (limit > ApiLimits.MaxRequestBytes && !hasWorker)
        throw new InvalidOperationException(name + " above 40000000 requires an isolated validation worker.");
    return limit;
}
var modelInputBytes = ReadModelSize("EINVOICE_MAX_MODEL_BYTES", ApiLimits.MaxRequestBytes, !string.IsNullOrWhiteSpace(workerPath));
var explicitModelLimit = Environment.GetEnvironmentVariable("EINVOICE_MAX_MODEL_BYTES") is not null;
var batchInputBytes = ReadModelSize("EINVOICE_MAX_BATCH_JSON_BYTES", ApiLimits.MaxRequestBytes, !string.IsNullOrWhiteSpace(workerPath));
if ((modelInputBytes > ApiLimits.MaxRequestBytes || batchInputBytes > ApiLimits.MaxRequestBytes) && !ApiModelIsolation.HasBoundedLinuxMemory())
    throw new InvalidOperationException("Large model processing requires a finite Linux cgroup v2 memory limit for the API process.");
static InvoiceReadLimits ModelLimits(int maximum) => maximum > ApiLimits.MaxRequestBytes
    ? new InvoiceReadLimits(maximum, maximum, maximum, maximum)
    : new InvoiceReadLimits(maximum, Math.Min(maximum, 20_000_000), Math.Min(maximum, 5_000_000), Math.Min(maximum, 10_000_000));
var modelLimits = ModelLimits(modelInputBytes);
var batchXmlBytes = Math.Min(batchInputBytes, validationInputBytes);
var batchLimits = new BatchValidationOptions
{
    MaximumDocumentBytes = validationInputBytes,
    MaximumJsonDocumentBytes = batchInputBytes > ApiLimits.MaxRequestBytes ? batchInputBytes : Math.Min(batchInputBytes, InvoiceJson.MaximumBytes),
    MaximumBatchJsonBytes = batchInputBytes,
    MaximumBatchXmlBytes = batchXmlBytes,
    InvoiceProcessingLimits = batchInputBytes > ApiLimits.MaxRequestBytes ? ModelLimits(batchXmlBytes) : null
};
var largeModelGate = new SemaphoreSlim(1, 1);
var hybridSizeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_HYBRID_BYTES");
var hybridInputBytes = string.IsNullOrWhiteSpace(workerPath) ? ApiLimits.MaxRequestBytes : XmlInputLimits.HardMaxBytes;
if (hybridSizeSetting is not null && (!int.TryParse(hybridSizeSetting, out hybridInputBytes) || hybridInputBytes is < 1 or > XmlInputLimits.HardMaxBytes))
    throw new InvalidOperationException("EINVOICE_MAX_HYBRID_BYTES must be between 1 and 100000000.");
var hybridCountSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_HYBRID_ATTACHMENTS");
var hybridAttachmentCount = 32;
if (hybridCountSetting is not null && (!int.TryParse(hybridCountSetting, out hybridAttachmentCount) || hybridAttachmentCount is < 1 or > 10_000))
    throw new InvalidOperationException("EINVOICE_MAX_HYBRID_ATTACHMENTS must be between 1 and 10000.");
var hybridIndexSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_HYBRID_INDEX_BYTES");
var hybridIndexBytes = 8_000_000;
if (hybridIndexSetting is not null && (!int.TryParse(hybridIndexSetting, out hybridIndexBytes) || hybridIndexBytes is < 1 or > 100_000_000))
    throw new InvalidOperationException("EINVOICE_MAX_HYBRID_INDEX_BYTES must be between 1 and 100000000.");
var hybridTimeoutSetting = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_TIMEOUT_SECONDS");
var hybridTimeoutSeconds = 120;
if (hybridTimeoutSetting is not null && (!int.TryParse(hybridTimeoutSetting, out hybridTimeoutSeconds) || hybridTimeoutSeconds is < 1 or > 3600))
    throw new InvalidOperationException("EINVOICE_HYBRID_TIMEOUT_SECONDS must be between 1 and 3600.");
var hybridTimeout = TimeSpan.FromSeconds(hybridTimeoutSeconds);
HybridPdfLimits CreateHybridReadLimits() => ApiHybridReadLimits.Create(hybridInputBytes, hybridAttachmentCount, hybridIndexBytes, ApiLimits.MaxRequestBytes);
var publicKeyPath = Environment.GetEnvironmentVariable("EINVOICE_RULE_PUBLIC_KEY_PATH");
var signaturePath = Environment.GetEnvironmentVariable("EINVOICE_RULE_SIGNATURE_PATH");
SignedRuleTrust? ruleTrust = null;
string? workerPublicKey = null, workerSignature = null;
if (mode == "production")
{
    if (string.IsNullOrWhiteSpace(workerPath) || !Path.IsPathFullyQualified(workerPath) || !File.Exists(workerPath))
        throw new InvalidOperationException("Production requires an available absolute validation worker path.");
    if (string.IsNullOrWhiteSpace(publicKeyPath) || !Path.IsPathFullyQualified(publicKeyPath) ||
        string.IsNullOrWhiteSpace(signaturePath) || !Path.IsPathFullyQualified(signaturePath))
        throw new InvalidOperationException("Production requires absolute public key and signature paths.");
    var relativeKey = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(publicKeyPath));
    if (!Path.IsPathRooted(relativeKey) && relativeKey != ".." && !relativeKey.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidOperationException("The trusted public key must be provisioned outside the rule package.");
    var pem = Encoding.UTF8.GetString(SignedRuleTrust.ReadProtectedFile(publicKeyPath, 16384)).Trim();
    if (!pem.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) && !pem.StartsWith("-----BEGIN RSA PUBLIC KEY-----", StringComparison.Ordinal))
        throw new InvalidDataException("Expected a PEM RSA public key.");
    using var rsa = RSA.Create();
    rsa.ImportFromPem(pem);
    var key = rsa.ExportSubjectPublicKeyInfo();
    var proof = SignedRuleTrust.ReadProtectedFile(signaturePath, 8192);
    ruleTrust = new SignedRuleTrust(key, proof);
    workerPublicKey = Convert.ToBase64String(key);
    workerSignature = Convert.ToBase64String(proof);
}
else if (publicKeyPath is not null || signaturePath is not null)
    throw new InvalidOperationException("Rule trust paths require production mode.");
var initialPackage = ruleTrust is null ? PortableRulePackage.LoadWithIdentity(packageRoot) : ruleTrust.LoadWithIdentity(packageRoot);
var sdk = new EInvoiceSdk(initialPackage.Registry);
var cgroupRoot = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_CGROUP_ROOT");
if (string.IsNullOrWhiteSpace(cgroupRoot)) cgroupRoot = null;
var bubblewrap = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_BWRAP");
var workerRoot = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER_ROOT");
if (string.IsNullOrWhiteSpace(bubblewrap)) bubblewrap = null;
if (string.IsNullOrWhiteSpace(workerRoot)) workerRoot = null;
if ((bubblewrap is null) != (workerRoot is null))
    throw new InvalidOperationException("EINVOICE_VALIDATION_BWRAP and EINVOICE_VALIDATION_WORKER_ROOT must be configured together.");
if (mode == "production")
{
    if (!OperatingSystem.IsLinux())
        throw new PlatformNotSupportedException("Production API validation requires the Linux bubblewrap sandbox.");
    if (bubblewrap is null || workerRoot is null || !Path.IsPathFullyQualified(bubblewrap) || !File.Exists(bubblewrap) ||
        !Path.IsPathFullyQualified(workerRoot) || !Directory.Exists(workerRoot) ||
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(workerRoot)) == Path.GetPathRoot(Path.GetFullPath(workerRoot)))
        throw new InvalidOperationException("Production requires an available absolute bubblewrap executable and non-root worker directory.");
    var relativeWorker = Path.GetRelativePath(Path.GetFullPath(workerRoot), Path.GetFullPath(workerPath!));
    if (Path.IsPathRooted(relativeWorker) || relativeWorker == ".." || relativeWorker.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidOperationException("Production worker must be inside the sandbox worker directory.");
}
IsolatedValidator? isolatedValidator = null;
ValidationWorkerOptions? isolatedOptions = null;
if (!string.IsNullOrWhiteSpace(workerPath))
{
    if (!Path.IsPathFullyQualified(workerPath))
        throw new InvalidOperationException("EINVOICE_VALIDATION_WORKER must be an absolute path.");
    var workerTimeout = ReadWorkerLimit("EINVOICE_VALIDATION_TIMEOUT_SECONDS", 30, 1, 3600);
    var workerMemory = ReadWorkerLimit("EINVOICE_VALIDATION_WORKING_SET_BYTES", 1_000_000_000, 64_000_000, 16_000_000_000);
    var workerHeap = ReadWorkerLimit("EINVOICE_VALIDATION_MANAGED_HEAP_BYTES", 512_000_000, 32_000_000, workerMemory);
    isolatedOptions = new ValidationWorkerOptions(workerPath, [], TimeSpan.FromSeconds(workerTimeout), workerMemory, workerHeap, cgroupRoot,
        LinuxBubblewrap: bubblewrap, LinuxWorkerRoot: workerRoot)
    {
        PrewarmRules = string.Equals(Environment.GetEnvironmentVariable("EINVOICE_PREWARM_RULES"), "true", StringComparison.OrdinalIgnoreCase),
        InputLimits = validationInputLimits,
        RuleTrustPublicKey = workerPublicKey,
        RuleTrustSignature = workerSignature
    };
    isolatedValidator = new IsolatedValidator(isolatedOptions);
}
else if (cgroupRoot is not null || bubblewrap is not null)
    throw new InvalidOperationException("Worker isolation configuration requires EINVOICE_VALIDATION_WORKER.");
// French composites use an independently configured signed CDAR baseline, never a request-supplied path.
IsolatedValidator? frenchWorker = null;
string? frenchPackageRoot = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_PACKAGE_PATH");
string? frenchVersion = null;
bool frenchCdarSchemaConfigured = false, frenchReportingSchemaConfigured = false;
if (!string.IsNullOrWhiteSpace(frenchPackageRoot))
{
    var frenchKeyPath = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_PUBLIC_KEY_PATH");
    var frenchSignaturePath = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_SIGNATURE_PATH");
    if (isolatedOptions is null || !Path.IsPathFullyQualified(frenchPackageRoot) ||
        string.IsNullOrWhiteSpace(frenchKeyPath) || !Path.IsPathFullyQualified(frenchKeyPath) ||
        string.IsNullOrWhiteSpace(frenchSignaturePath) || !Path.IsPathFullyQualified(frenchSignaturePath))
        throw new InvalidOperationException("French validation requires an isolated worker and a signed package configuration.");
    var frenchRoot = Path.GetFullPath(frenchPackageRoot);
    var keyRelative = Path.GetRelativePath(frenchRoot, frenchKeyPath);
    if (!Path.IsPathRooted(keyRelative) && keyRelative != ".." && !keyRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidOperationException("French trust key must be outside the package.");
    var frenchPem = Encoding.UTF8.GetString(SignedRuleTrust.ReadProtectedFile(frenchKeyPath, 16384));
    using var frenchRsa = RSA.Create();
    frenchRsa.ImportFromPem(frenchPem);
    var frenchKey = frenchRsa.ExportSubjectPublicKeyInfo();
    var frenchSignature = SignedRuleTrust.ReadProtectedFile(frenchSignaturePath, 8192);
    var frenchPackage = new SignedRuleTrust(frenchKey, frenchSignature).LoadWithIdentity(frenchPackageRoot);
    if (frenchPackage.Standard != "france-cdar" || frenchPackage.Version != "1.4.0.04")
        throw new InvalidOperationException("French worker requires the supported authenticated CDAR baseline.");
    frenchVersion = frenchPackage.Version;
    string? GetFrenchSetting(string name) => Environment.GetEnvironmentVariable("EINVOICE_FRANCE_" + name);
    var cdarDir = GetFrenchSetting("CDAR_SCHEMA_DIR"); var cdarHash = GetFrenchSetting("CDAR_SCHEMA_SHA256");
    var reportDir = GetFrenchSetting("REPORTING_SCHEMA_DIR"); var reportHash = GetFrenchSetting("REPORTING_SCHEMA_SHA256");
    var codePath = GetFrenchSetting("CODELIST_PATH"); var codeHash = GetFrenchSetting("CODELIST_SHA256");
    bool InvalidPair(string? path, string? hash) => (path is null) != (hash is null) ||
        path is not null && (string.IsNullOrWhiteSpace(path) || path.Length > 1024 || Path.IsPathRooted(path) ||
        Path.GetRelativePath(frenchRoot, Path.GetFullPath(path, frenchRoot)).StartsWith("..", StringComparison.Ordinal) ||
        hash!.Length != 64 || hash!.Any(c => !char.IsAsciiHexDigit(c)));
    if (InvalidPair(cdarDir, cdarHash) || InvalidPair(reportDir, reportHash) || InvalidPair(codePath, codeHash))
        throw new InvalidOperationException("French artifact paths must be relative to the signed package root and paired with SHA-256 identities.");
    frenchCdarSchemaConfigured = cdarDir is not null;
    frenchReportingSchemaConfigured = reportDir is not null;
    frenchWorker = new IsolatedValidator(isolatedOptions with
    {
        RuleTrustPublicKey = Convert.ToBase64String(frenchKey), RuleTrustSignature = Convert.ToBase64String(frenchSignature),
        ExpectedManifestSha256 = frenchPackage.ManifestSha256, ExpectedEngineIdentity = ValidationEngineIdentity.Current,
        ExpectedFrenchAssemblyId = typeof(EInvoice.SDK.France.FrenchCdar15EntryPoint).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
        FrenchArtifacts = new(cdarDir, cdarHash, reportDir, reportHash, codePath, codeHash)
    });
}
// Invoice validation has an independently signed package and worker admission queue.
IsolatedValidator? frenchInvoiceWorker = null;
string? frenchInvoiceRoot = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_PACKAGE_PATH");
string? frenchInvoiceVersion = null;
bool frenchInvoiceSchemaConfigured = false;
if (!string.IsNullOrWhiteSpace(frenchInvoiceRoot))
{
    var keyPath = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_PUBLIC_KEY_PATH");
    var frenchInvoiceSignaturePath = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_SIGNATURE_PATH");
    if (isolatedOptions is null || !Path.IsPathFullyQualified(frenchInvoiceRoot) ||
        string.IsNullOrWhiteSpace(keyPath) || !Path.IsPathFullyQualified(keyPath) ||
        string.IsNullOrWhiteSpace(frenchInvoiceSignaturePath) || !Path.IsPathFullyQualified(frenchInvoiceSignaturePath))
        throw new InvalidOperationException("French invoice validation requires an isolated worker and a signed package configuration.");
    var root = Path.GetFullPath(frenchInvoiceRoot);
    var keyRelative = Path.GetRelativePath(root, keyPath);
    if (!Path.IsPathRooted(keyRelative) && keyRelative != ".." && !keyRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidOperationException("French invoice trust key must be outside the package.");
    using var rsa = RSA.Create();
    rsa.ImportFromPem(Encoding.UTF8.GetString(SignedRuleTrust.ReadProtectedFile(keyPath, 16384)));
    var key = rsa.ExportSubjectPublicKeyInfo();
    var signature = SignedRuleTrust.ReadProtectedFile(frenchInvoiceSignaturePath, 8192);
    var package = new SignedRuleTrust(key, signature).LoadWithIdentity(root);
    if (package.Standard != "france-invoice" || package.Version is not ("1.4.0.04" or "1.5-partial-facturx-1.10.0"))
        throw new InvalidOperationException("Unsupported French invoice baseline.");
    frenchInvoiceVersion = package.Version;
    var schemaDir = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_SCHEMA_DIR");
    var schemaHash = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_SCHEMA_SHA256");
    var codePath = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_CODELIST_PATH");
    var codeHash = Environment.GetEnvironmentVariable("EINVOICE_FRANCE_INVOICE_CODELIST_SHA256");
    bool InvalidInvoicePair(string? path, string? hash) => (path is null) != (hash is null) ||
        path is not null && (string.IsNullOrWhiteSpace(path) || path.Length > 1024 || Path.IsPathRooted(path) ||
        Path.GetRelativePath(root, Path.GetFullPath(path, root)).StartsWith("..", StringComparison.Ordinal) ||
        hash!.Length != 64 || hash!.Any(c => !char.IsAsciiHexDigit(c)));
    if (InvalidInvoicePair(schemaDir, schemaHash) || InvalidInvoicePair(codePath, codeHash))
        throw new InvalidOperationException("French invoice artifact paths must be relative to the signed package root and paired with SHA-256 identities.");
    frenchInvoiceSchemaConfigured = schemaDir is not null;
    frenchInvoiceWorker = new IsolatedValidator(isolatedOptions with
    {
        RuleTrustPublicKey = Convert.ToBase64String(key), RuleTrustSignature = Convert.ToBase64String(signature),
        ExpectedManifestSha256 = package.ManifestSha256, ExpectedEngineIdentity = ValidationEngineIdentity.Current,
        ExpectedFrenchAssemblyId = typeof(EInvoice.SDK.France.FrenchCdar15EntryPoint).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
        FrenchArtifacts = new(schemaDir, schemaHash, null, null, codePath, codeHash)
    });
}
var activationScope = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_SCOPE");
var activationMetadataPath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_METADATA_PATH");
var activationSignaturePath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_SIGNATURE_PATH");
var activationKeyPath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_KEY_PATH");
var activationStatePath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_STATE_PATH");
var activationSmokePath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_SMOKE_XML_PATH");
var updatePath = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_UPDATE_PATH");
var updateRoot = Environment.GetEnvironmentVariable("EINVOICE_ACTIVATION_UPDATE_ROOT");
IsolatedRuleActivationValidator? activatedValidator = null;
RuleActivationManager? activationManager = null;
byte[]? activationSmoke = null;
string? activationAuthoritySha256 = null;
FileRuleActivationState? activationState = null;
if (new[] { activationScope, activationMetadataPath, activationSignaturePath, activationKeyPath, activationStatePath, activationSmokePath }.Any(value => value is not null))
{
    if (mode != "production" || isolatedOptions is null || workerPublicKey is null || workerSignature is null ||
        string.IsNullOrWhiteSpace(activationScope) ||
        new[] { activationMetadataPath, activationSignaturePath, activationKeyPath, activationStatePath, activationSmokePath }
            .Any(value => string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value)))
        throw new InvalidOperationException("Rule activation requires production worker trust and all absolute activation paths.");
    foreach (var path in new[] { activationMetadataPath!, activationSignaturePath!, activationKeyPath!, activationStatePath!, activationSmokePath! })
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(path));
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Activation trust and state must be provisioned outside the rule package.");
    }
    var activationKey = RSA.Create();
    var activationPem = Encoding.UTF8.GetString(SignedRuleTrust.ReadProtectedFile(activationKeyPath!, 16384)).Trim();
    if (!activationPem.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) &&
        !activationPem.StartsWith("-----BEGIN RSA PUBLIC KEY-----", StringComparison.Ordinal))
        throw new InvalidDataException("Expected a PEM RSA activation public key.");
    activationKey.ImportFromPem(activationPem);
    activationAuthoritySha256 = Convert.ToHexString(SHA256.HashData(activationKey.ExportSubjectPublicKeyInfo())).ToLowerInvariant();
    var packageKey = RSA.Create();
    packageKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(workerPublicKey), out _);
    activationState = new FileRuleActivationState(activationStatePath!, activationScope!);
    var manager = new RuleActivationManager(activationScope!, activationState, activationKey, packageKey, prewarmInProcess: false);
    var smoke = SignedRuleTrust.ReadProtectedFile(activationSmokePath!, 16384);
    activationSmoke = smoke;
    try
    {
        _ = manager.Activate(packageRoot, Convert.FromBase64String(workerSignature),
            SignedRuleTrust.ReadProtectedFile(activationMetadataPath!, 16384), SignedRuleTrust.ReadProtectedFile(activationSignaturePath!, 8192),
            candidate => string.Equals(candidate.Authorization.Version, ruleVersion, StringComparison.Ordinal) &&
                candidate.CreateIsolated(isolatedOptions! with { PrewarmRules = true }).ValidateAsync(smoke).GetAwaiter().GetResult().IsValid);
    }
    catch (InvalidOperationException) when (!string.IsNullOrWhiteSpace(updatePath) && !string.IsNullOrWhiteSpace(updateRoot))
    {
        var restorer = new RuleActivationUpdateWorker(manager, isolatedOptions!, updatePath!, updateRoot!, smoke,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RuleActivationUpdateWorker>.Instance);
        restorer.ApplyOnce();
        _ = manager.Capture();
    }
    activationManager = manager;
    activatedValidator = new IsolatedRuleActivationValidator(manager, isolatedOptions!);
}
if (isolatedValidator is null && string.Equals(Environment.GetEnvironmentVariable("EINVOICE_PREWARM_RULES"), "true", StringComparison.OrdinalIgnoreCase)) sdk.Prewarm();
var expectedKey = Encoding.UTF8.GetBytes(apiKey);
var qpdfPath = Environment.GetEnvironmentVariable("EINVOICE_QPDF_PATH");
var veraPdfPath = Environment.GetEnvironmentVariable("EINVOICE_VERAPDF_PATH");
var hybridWorkPath = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_WORK_PATH");
var hybridIccPath = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_ICC_PATH");
var hybridFontPath = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_FONT_PATH");
var ghostscriptPath = Environment.GetEnvironmentVariable("EINVOICE_GHOSTSCRIPT_PATH");
var pdfTextPath = Environment.GetEnvironmentVariable("EINVOICE_PDFTOTEXT_PATH");
if (qpdfPath is not null || veraPdfPath is not null || hybridWorkPath is not null)
{
    if (string.IsNullOrWhiteSpace(qpdfPath) || string.IsNullOrWhiteSpace(veraPdfPath) || string.IsNullOrWhiteSpace(hybridWorkPath) ||
        !Path.IsPathFullyQualified(qpdfPath) || !Path.IsPathFullyQualified(veraPdfPath) || !Path.IsPathFullyQualified(hybridWorkPath))
        throw new InvalidOperationException("EINVOICE_QPDF_PATH, EINVOICE_VERAPDF_PATH and EINVOICE_HYBRID_WORK_PATH must all be absolute paths.");
}
if (hybridFontPath is not null && hybridIccPath is null ||
    hybridIccPath is not null && (qpdfPath is null || !Path.IsPathFullyQualified(hybridIccPath)) ||
    hybridFontPath is not null && !Path.IsPathFullyQualified(hybridFontPath))
    throw new InvalidOperationException("Hybrid assets require absolute paths, an ICC profile and the configured hybrid tools.");
var hybridIcc = hybridIccPath is null ? null : ReadTrustedAsset(hybridIccPath, 4_000_000);
var hybridFont = hybridFontPath is null ? null : ReadTrustedAsset(hybridFontPath, 20_000_000);
if (pdfTextPath is not null && (qpdfPath is null || !Path.IsPathFullyQualified(pdfTextPath)) ||
    ghostscriptPath is not null && (hybridIcc is null || pdfTextPath is null || !Path.IsPathFullyQualified(ghostscriptPath)))
    throw new InvalidOperationException("PDF comparison requires an absolute pdftotext path and hybrid tools; conversion also requires an ICC profile and absolute Ghostscript path.");
var idempotencyPath = Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_PATH");
var idempotencySizeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES");
var idempotencyContentBytes = FileIssuanceIdempotency.DefaultMaximumContentBytes;
if (idempotencySizeSetting is not null && (idempotencyPath is null || !int.TryParse(idempotencySizeSetting, out idempotencyContentBytes) ||
    idempotencyContentBytes is < 1 or > FileIssuanceIdempotency.HardMaximumContentBytes ||
    (idempotencyContentBytes > FileIssuanceIdempotency.DefaultMaximumContentBytes && batchInputBytes <= ApiLimits.MaxRequestBytes)))
    throw new InvalidOperationException("Invalid idempotency content limit or large batch configuration.");
var idempotency = idempotencyPath is null ? null : new FileIssuanceIdempotency(idempotencyPath,
    Math.Max(ApiLimits.MaxRequestBytes, batchInputBytes), idempotencyContentBytes);
var builder = WebApplication.CreateBuilder(args);
if (updatePath is not null || updateRoot is not null)
{
    if (activationManager is null || isolatedOptions is null || activationSmoke is null ||
        string.IsNullOrWhiteSpace(updatePath) || string.IsNullOrWhiteSpace(updateRoot))
        throw new InvalidOperationException("Live rule updates require protected activation and both update paths.");
    builder.Services.AddHostedService(serviceProvider => new RuleActivationUpdateWorker(activationManager!, isolatedOptions!,
        updatePath!, updateRoot!, activationSmoke!, serviceProvider.GetRequiredService<ILogger<RuleActivationUpdateWorker>>()));
}
builder.Services.AddSingleton(new ApiMetrics(ruleVersion, activationManager is null ? null : () => activationManager!.Capture().Authorization.Version));
builder.Services.AddSingleton(RequestAdmission.FromSetting(Environment.GetEnvironmentVariable("EINVOICE_API_MAX_CONCURRENT_REQUESTS")));
builder.Services.AddHostedService<RequestDrainService>();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Math.Max(Math.Max(modelInputBytes, batchInputBytes), Math.Max(ApiLimits.MaxRequestBytes, Math.Max(validationInputBytes, hybridInputBytes))));
FileWebhookOutbox? webhookOutbox = null;
var webhookUrl = Environment.GetEnvironmentVariable("EINVOICE_WEBHOOK_URL");
var webhookKey = Environment.GetEnvironmentVariable("EINVOICE_WEBHOOK_KEY_BASE64");
var webhookDirectory = Environment.GetEnvironmentVariable("EINVOICE_WEBHOOK_OUTBOX_PATH");
var maxPendingSetting = Environment.GetEnvironmentVariable("EINVOICE_WEBHOOK_MAX_PENDING");
if (webhookUrl is not null || webhookKey is not null || webhookDirectory is not null)
{
    if (string.IsNullOrWhiteSpace(webhookUrl) || string.IsNullOrWhiteSpace(webhookKey) || string.IsNullOrWhiteSpace(webhookDirectory) || !Path.IsPathFullyQualified(webhookDirectory))
        throw new InvalidOperationException("Webhook URL, base64 key and absolute outbox path must all be configured.");
    var secret = Convert.FromBase64String(webhookKey);
    WebhookSender sender;
    try
    {
        sender = new WebhookSender(new Uri(webhookUrl), secret, TimeSpan.FromSeconds(15));
    }
    finally { CryptographicOperations.ZeroMemory(secret); }
    var maxPending = 10_000;
    if (maxPendingSetting is not null && (!int.TryParse(maxPendingSetting, out maxPending) || maxPending is < 1 or > 100_000))
        throw new InvalidOperationException("EINVOICE_WEBHOOK_MAX_PENDING must be between 1 and 100000.");
    webhookOutbox = new FileWebhookOutbox(webhookDirectory, maxPending);
    builder.Services.AddSingleton<IWebhookSender>(_ => sender);
    builder.Services.AddSingleton(webhookOutbox);
    builder.Services.AddHostedService<WebhookDeliveryWorker>();
}
else if (maxPendingSetting is not null)
    throw new InvalidOperationException("EINVOICE_WEBHOOK_MAX_PENDING requires a configured webhook outbox.");
var readiness = new RuleReadiness(packageRoot, ruleVersion, webhookOutbox, ruleTrust, activationManager);
builder.Services.AddSingleton<ValidationJobs>();
builder.Services.AddHostedService<ValidationJobs>(sp => sp.GetRequiredService<ValidationJobs>());
var app = builder.Build();
var metrics = app.Services.GetRequiredService<ApiMetrics>();
app.Use(async (HttpContext context, RequestDelegate next) =>
{
    if (HttpMethods.IsPost(context.Request.Method) && IssuanceSafety.IsIssuancePath(context.Request.Path.Value))
    {
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }
    await next(context);
});
app.UseMiddleware<RequestAdmissionMiddleware>();
app.Use(async (HttpContext context, RequestDelegate next) =>
{
    var path = context.Request.Path.Value?.TrimEnd('/');
    var largeModel = modelInputBytes > ApiLimits.MaxRequestBytes &&
        (string.Equals(path, "/v1/invoices/inspect", StringComparison.OrdinalIgnoreCase) || string.Equals(path, "/v1/invoices/convert", StringComparison.OrdinalIgnoreCase));
    var largeBatch = batchInputBytes > ApiLimits.MaxRequestBytes && string.Equals(path, "/v1/invoices/issue-xml-batch", StringComparison.OrdinalIgnoreCase);
    if (!largeModel && !largeBatch) { await next(context); return; }
    if (!largeModelGate.Wait(0))
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers["Retry-After"] = "1";
        return;
    }
    try { await next(context); }
    finally { largeModelGate.Release(); }
});
app.Use(async (HttpContext context, RequestDelegate next) =>
{
    var operation = context.Request.Path.Value switch
    {
        "/v1/invoices/inspect" => 0,
        "/v1/invoices/validate" => 1,
        "/v1/invoices/convert" => 2,
        _ => -1
    };
    if (operation < 0)
    {
        await next(context);
        return;
    }
    var operationName = operation switch
    {
        0 => "inspect",
        1 => "validate",
        _ => "convert"
    };
    using var activity = ApiTelemetry.Source.StartActivity("invoice.api." + operationName);
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    var status = 500;
    try
    {
        await next(context);
        status = context.Response.StatusCode;
    }
    finally
    {
        metrics.Record(operation, status);
        var statusClass = status switch
        {
            >= 200 and < 300 => "2xx",
            >= 300 and < 400 => "3xx",
            >= 400 and < 500 => "4xx",
            >= 500 and < 600 => "5xx",
            _ => "other"
        };
        activity?.SetTag("http.status_class", statusClass);
        ApiTelemetry.Record(operationName, status, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
});

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGet("/readyz", async () =>
{
    if (app.Lifetime.ApplicationStopping.IsCancellationRequested)
        return Results.Json(new
        {
            status = "not_ready"
        }, statusCode: 503);
    var ready = await readiness.IsReadyAsync();
    if (activationManager is not null)
    {
        try { _ = activationManager.Capture(); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException)) { ready = false; }
    }
    if (workerPath is not null && !File.Exists(workerPath))
        ready = false;
    return ready ? Results.Ok(new
    {
        status = "ready"
    }) : Results.Json(new
    {
        status = "not_ready"
    }, statusCode: 503);
});

var invoices = app.MapGroup("/v1/invoices").AddEndpointFilter(async (context, next) =>
{
    var authorization = context.HttpContext.Request.Headers.Authorization.ToString();
    const string prefix = "Bearer ";
    if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        return Results.Unauthorized();
    var supplied = Encoding.UTF8.GetBytes(authorization[prefix.Length..]);
    if (!CryptographicOperations.FixedTimeEquals(supplied, expectedKey))
        return Results.Unauthorized();
    if (activationManager is not null && HttpMethods.IsPost(context.HttpContext.Request.Method) &&
        IssuanceSafety.IsIssuancePath(context.HttpContext.Request.Path.Value) && context.HttpContext.Request.Headers.ContainsKey("Idempotency-Key") &&
        (!context.HttpContext.Request.Headers.TryGetValue("Idempotency-Mode", out var modes) || modes.Count != 1 || modes[0] != "shared-v1"))
        return Results.Problem(statusCode: 400, title: "Activated issuance with an idempotency key requires shared-v1 mode.");
    return await next(context);
});

SharedIssuanceContext CaptureSharedContext()
{
    if (activationManager is not null)
    {
        var active = activationManager.Capture();
        var state = activationState!.Read(activationScope!);
        if (state.Sequence != active.Authorization.Sequence || state.AuthorizationSha256 is null)
            throw new InvalidOperationException("The active validation authorization changed.");
        var key = Convert.FromBase64String(active.RuleTrustPublicKey);
        var activePackage = new SignedRuleTrust(key, Convert.FromBase64String(active.RuleTrustSignature)).LoadWithIdentity(active.PackageRoot);
        if (!string.Equals(activePackage.ManifestSha256, active.Package.ManifestSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The active validation package changed.");
        return SharedIssuanceContext.Create(activePackage, active.Authorization.Version, key) with
        { ActivationAuthorizationSha256 = state.AuthorizationSha256, ActivationAuthoritySha256 = activationAuthoritySha256! };
    }
    var package = ruleTrust is null ? PortableRulePackage.LoadWithIdentity(packageRoot) : ruleTrust.LoadWithIdentity(packageRoot);
    if (isolatedValidator is null && !string.Equals(package.ManifestSha256, initialPackage.ManifestSha256, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("The in-process rule snapshot differs from the installed package.");
    return SharedIssuanceContext.Create(package, ruleVersion, workerPublicKey is null ? null : Convert.FromBase64String(workerPublicKey));
}

async Task<Result> ValidateIssuanceAsync(byte[] xml, HttpRequest request, CancellationToken token)
{
    var original = SHA256.HashData(xml);
    var context = request.HttpContext.Items["shared-issuance-context"] as SharedIssuanceContext;
    Result result;
    if (context is not null)
    {
        if (activatedValidator is not null)
        {
            var active = activationManager!.Capture();
            if (CaptureSharedContext() != context) throw new InvalidOperationException("The active validation context changed.");
            result = (await activatedValidator.ValidateWithExpectedContextAsync(xml, active.Authorization, context.EngineIdentity, token)).Result;
        }
        else result = isolatedValidator is null ? sdk.Validate(xml, ruleVersion) :
            await isolatedValidator.ValidateWithExpectedContextAsync(xml, packageRoot, ruleVersion, context.ManifestSha256, context.EngineIdentity, token);
    }
    else result = activatedValidator is not null ? (await activatedValidator.ValidateWithContextAsync(xml, token)).Result :
        isolatedValidator is null ? sdk.Validate(xml, ruleVersion) : await isolatedValidator.ValidateAsync(xml, packageRoot, ruleVersion, token);
    return IssuanceSafety.CheckValidation(xml, original, result);
}

NationalRoutes.Map(invoices, (request, ct) => ReadBoundedAsync(request, ct),
    initialPackage.Standard == "peppol" && ruleVersion == "3.1.0" ? ValidateIssuanceAsync : null,
    initialPackage.Standard == "oioubl" && ruleVersion == EInvoice.Countries.Denmark.OioUbl.Rules ? ValidateIssuanceAsync : null);
PolandRoutes.Map(invoices, (request, ct) => ReadBoundedAsync(request, ct));
invoices.MapGet("/metrics", () => Results.Text(metrics.Render(), "text/plain; version=0.0.4; charset=utf-8"));

invoices.MapPost("/issue-xml", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an application/json invoice input.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    return await ExecuteIssuanceAsync(request, input.Bytes!, "issue-xml", "application/xml", "invoice.xml", idempotency, async () =>
    {
        byte[] xml;
        try { xml = InvoiceJson.PrepareXml(InvoiceJson.Read(input.Bytes!)); }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException)
        {
            if (Environment.GetEnvironmentVariable("EINVOICE_HYBRID_DEBUG_DIAGNOSTICS") == "1")
                Console.Error.WriteLine($"Synthetic issuance preparation failed: {ex.GetType().Name}: {ex.Message}");
            return (null, Results.Problem(statusCode: 400, title: "Invoice input could not be prepared."));
        }
        Result result;
        try
        {
            result = await ValidateIssuanceAsync(xml, request, cancellationToken);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        { return (null, Results.Problem(statusCode: 503, title: "Invoice validation is unavailable.")); }
        if (!result.IsValid)
            return (null, Results.Json(new { outcome = result.Outcome, result.Complete, result.Issues },
                statusCode: result.Outcome == "rejected" ? 422 : 503));
        request.HttpContext.Items["shared-issuance-diagnostic"] = JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues });
        return (xml, null);
    }, cancellationToken, CaptureSharedContext);
});

invoices.MapPost("/issue-existing-pdf", async (HttpRequest request, string profile, bool? convert, CancellationToken cancellationToken) =>
{
    var convertPdf = convert ?? true;
    if (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null ||
        convertPdf && (hybridIcc is null || ghostscriptPath is null || pdfTextPath is null))
        return Results.Problem(statusCode: 503, title: "Existing PDF issuance is not configured.");
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: 415, title: "Expected an application/json request.");
    if (string.IsNullOrWhiteSpace(profile) || profile.Length > 128)
        return Results.Problem(statusCode: 400, title: "A bounded hybrid profile is required.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    return await ExecuteIssuanceAsync(request, input.Bytes!, "issue-existing-pdf/" + (convertPdf ? "convert/" : "template/") + profile, "application/pdf", "invoice.pdf", idempotency, async () =>
    {
        ExistingPdfJsonInput envelope;
        byte[] xml;
        try
        {
            envelope = ExistingPdfJson.Read(input.Bytes!);
            xml = InvoiceJson.PrepareXml(InvoiceJson.Read(envelope.InvoiceJson));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException)
        { return (null, Results.Problem(statusCode: 400, title: "Invoice input could not be prepared.")); }
        Result validation;
        try
        {
            validation = await ValidateIssuanceAsync(xml, request, cancellationToken);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
        { return (null, Results.Problem(statusCode: 503, title: "Invoice validation is unavailable.")); }
        if (!validation.IsValid)
            return (null, Results.Json(new { outcome = validation.Outcome, validation.Complete, validation.Issues },
                statusCode: validation.Outcome == "rejected" ? 422 : 503));
        request.HttpContext.Items["shared-issuance-diagnostic"] = JsonSerializer.Serialize(new { outcome = validation.Outcome, validation.Complete, validation.Issues });
        var work = Path.Combine(hybridWorkPath, "qpdf");
        var pdfA = new VeraPdfValidator(veraPdfPath, Path.Combine(hybridWorkPath, "verapdf"));
        var writer = new HybridInvoiceWriter(new QpdfHybridWriter(qpdfPath, work), new QpdfHybridBackend(qpdfPath, work), pdfA,
            candidate => candidate.AsSpan().SequenceEqual(xml) ? validation : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
        var result = convertPdf
            ? new ExistingPdfHybridIssuer(new GhostscriptPdfA3Converter(ghostscriptPath!, qpdfPath, pdfTextPath!, Path.Combine(hybridWorkPath, "convert"), hybridIcc!, pdfA), writer).Issue(envelope.Pdf, xml, profile)
            : writer.Write(envelope.Pdf, xml, profile);
        if (!result.Succeeded) return (null, Results.Json(new { outcome = "incomplete", complete = false, result.Issues }, statusCode: 503));
        return (result.Pdf!, null);
    }, cancellationToken, CaptureSharedContext, context =>
    {
        var envelope = ExistingPdfJson.Read(input.Bytes!);
        return convertPdf
            ? SharedIssuanceIdempotency.Fingerprint(context, "issue-existing-pdf", [profile, "convert"], envelope.InvoiceJson, envelope.Pdf, hybridIcc!)
            : SharedIssuanceIdempotency.Fingerprint(context, "issue-existing-pdf", [profile, "template"], envelope.InvoiceJson, envelope.Pdf);
    });
});

invoices.MapPost("/issue-xml-batch", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: 415, title: "Expected an application/json batch.");
    var input = await ReadBoundedAsync(request, cancellationToken, batchInputBytes);
    if (input.Error is not null) return ProblemFor(input.Error);
    return await ExecuteIssuanceAsync(request, input.Bytes!, "issue-xml-batch", "application/json", "batch.json", idempotency, async () =>
    {
        try
        {
            var results = await JsonInvoiceBatch.IssueAsync(input.Bytes!, (xml, token) => ValidateIssuanceAsync(xml, request, token),
                batchLimits, cancellationToken: cancellationToken);
            var outcome = results.Any(x => x.Outcome == "incomplete") ? "incomplete" : results.Any(x => x.Outcome == "rejected") ? "rejected" : "valid";
            request.HttpContext.Items["shared-issuance-diagnostic"] = JsonSerializer.Serialize(new { outcome, count = results.Count });
            request.HttpContext.Items["shared-issuance-exit"] = outcome == "valid" ? 0 : outcome == "rejected" ? 2 : 3;
            return (JsonSerializer.SerializeToUtf8Bytes(new { documents = results }, new JsonSerializerOptions(JsonSerializerDefaults.Web)), null);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        { return (null, Results.Problem(statusCode: 400, title: "Invalid invoice batch.")); }
    }, cancellationToken, CaptureSharedContext, context => SharedIssuanceIdempotency.Fingerprint(context, "issue-xml-batch",
        batchInputBytes > ApiLimits.MaxRequestBytes ? [$"large-input:{batchInputBytes}:{batchXmlBytes}"] : [], input.Bytes!));
});

invoices.MapPost("/hybrid/compare", async (HttpRequest request, string? culture, string? level, string? jurisdiction, CancellationToken cancellationToken) =>
{
    if (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null || pdfTextPath is null)
        return Results.Problem(statusCode: 503, title: "PDF comparison is not configured.");
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: 415, title: "Expected a PDF document.");
    System.Globalization.CultureInfo locale;
    try { locale = System.Globalization.CultureInfo.GetCultureInfo(culture ?? "en-US"); }
    catch (System.Globalization.CultureNotFoundException) { return Results.Problem(statusCode: 400, title: "Unknown comparison culture."); }
    HybridInvoiceReadOptions selection;
    try { selection = HybridInvoiceReadOptions.Resolve(level, jurisdiction); }
    catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Unknown PDF/A level or jurisdiction."); }
    var input = await ReadBoundedAsync(request, cancellationToken, hybridInputBytes);
    if (input.Error is not null) return ProblemFor(input.Error);
    var limits = CreateHybridReadLimits();
    var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdfPath, Path.Combine(hybridWorkPath, "qpdf"), hybridTimeout),
        new VeraPdfValidator(veraPdfPath, Path.Combine(hybridWorkPath, "verapdf"), hybridTimeout, selection.Level, Math.Max(50_000_000, hybridInputBytes)), limits, selection.Jurisdiction);
    var extractor = new PdftotextInvoiceExtractor(pdfTextPath, Path.Combine(hybridWorkPath, "pdf-text"), locale, limits, hybridTimeout);
    var comparison = new HybridInvoiceComparer(reader, extractor).Compare(input.Bytes!);
    return Results.Ok(comparison);
});

invoices.MapPost("/issue-pdf", async (HttpRequest request, string profile, string? culture, string? design, CancellationToken cancellationToken) =>
{
    if (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null || hybridIcc is null || hybridFont is null)
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Hybrid invoice issuance is not configured.");
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an application/json invoice input.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    if (string.IsNullOrWhiteSpace(profile) || profile.Length > 128)
        return Results.Problem(statusCode: 400, title: "A bounded hybrid profile is required.");
    HybridInvoicePresentation presentation;
    try { presentation = HybridInvoicePresentation.Resolve(culture, design); }
    catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Unknown presentation culture or design."); }
    return await ExecuteIssuanceAsync(request, input.Bytes!, "issue-pdf/" + profile + "/" + presentation.Culture.Name + "/" + presentation.Design, "application/pdf", "invoice.pdf", idempotency, async () =>
    {
    byte[] xml;
    try { xml = InvoiceJson.PrepareXml(InvoiceJson.Read(input.Bytes!)); }
    catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException)
    {
        return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invoice input could not be prepared."));
    }
    Result validation;
    try
    {
        validation = await ValidateIssuanceAsync(xml, request, cancellationToken);
    }
    catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
    {
        return (null, Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Invoice validation is unavailable."));
    }
    if (!validation.IsValid)
        return (null, Results.Json(new { outcome = validation.Outcome, validation.Complete, validation.Issues },
            statusCode: validation.Outcome == "rejected" ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status503ServiceUnavailable));
    request.HttpContext.Items["shared-issuance-diagnostic"] = JsonSerializer.Serialize(new { outcome = validation.Outcome, validation.Complete, validation.Issues });
    var work = Path.Combine(hybridWorkPath, "qpdf");
    var writer = new HybridInvoiceWriter(new QpdfHybridWriter(qpdfPath, work), new QpdfHybridBackend(qpdfPath, work),
        new VeraPdfValidator(veraPdfPath, Path.Combine(hybridWorkPath, "verapdf")),
        candidate => candidate.AsSpan().SequenceEqual(xml) ? validation : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
    var generated = InvoiceIssuer.IssueValidated(xml, validation, new HybridInvoiceGenerator(writer), profile, hybridIcc, hybridFont,
        presentation.Culture, presentation.Design);
    if (!generated.Succeeded) return (null, Results.Json(new { outcome = "incomplete", complete = false, generated.Issues }, statusCode: 503));
    return (generated.Pdf!, null);
    }, cancellationToken, CaptureSharedContext, context =>
        SharedIssuanceIdempotency.Fingerprint(context, "issue-pdf", [profile, presentation.Culture.Name, presentation.Design.ToString()], input.Bytes!, hybridIcc!, hybridFont!));
});

invoices.MapPost("/render-html", async (HttpRequest request, string? culture, string? level, string? jurisdiction, CancellationToken cancellationToken) =>
{
    var pdf = string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase);
    if (!pdf && !HasXmlContentType(request))
        return Results.Problem(statusCode: 415, title: "Expected invoice XML or a hybrid PDF.");
    if (!pdf && (level is not null || jurisdiction is not null))
        return Results.Problem(statusCode: 400, title: "PDF options require a hybrid PDF.");
    System.Globalization.CultureInfo selectedCulture;
    HybridInvoiceReadOptions selection;
    try
    {
        selectedCulture = culture is null ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.GetCultureInfo(culture);
        selection = HybridInvoiceReadOptions.Resolve(level, jurisdiction);
    }
    catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Unknown rendering culture or PDF option."); }
    if (pdf && (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null))
        return Results.Problem(statusCode: 503, title: "Hybrid rendering is not configured.");
    var input = await ReadBoundedAsync(request, cancellationToken, pdf ? hybridInputBytes : ApiLimits.MaxRequestBytes);
    if (input.Error is not null) return ProblemFor(input.Error);
    InvoiceHtmlResult rendered;
    if (!pdf) rendered = InvoiceHtmlRenderer.RenderXml(input.Bytes!, selectedCulture);
    else
    {
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdfPath!, Path.Combine(hybridWorkPath!, "qpdf"), hybridTimeout),
            new VeraPdfValidator(veraPdfPath!, Path.Combine(hybridWorkPath!, "verapdf"), hybridTimeout, selection.Level, Math.Max(50_000_000, hybridInputBytes)), CreateHybridReadLimits(), selection.Jurisdiction);
        rendered = InvoiceHtmlRenderer.RenderHybrid(input.Bytes!, reader, selectedCulture);
    }
    if (!rendered.Succeeded) return Results.UnprocessableEntity(new { rendered.Issues, rendered.Omissions });
    request.HttpContext.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; sandbox";
    request.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
    request.HttpContext.Response.Headers["Cache-Control"] = "no-store";
    return Results.Content(rendered.Html!, "text/html; charset=utf-8");
});

invoices.MapPost("/hybrid/extract", async (HttpRequest request, string? level, string? jurisdiction, CancellationToken cancellationToken) =>
{
    if (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null)
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Hybrid invoice processing is not configured.");
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected a PDF document.");
    HybridInvoiceReadOptions selection;
    try { selection = HybridInvoiceReadOptions.Resolve(level, jurisdiction); }
    catch (ArgumentException) { return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown PDF/A level or jurisdiction."); }
    var input = await ReadBoundedAsync(request, cancellationToken, hybridInputBytes);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    var work = Path.Combine(hybridWorkPath, "qpdf");
    var validatorWork = Path.Combine(hybridWorkPath, "verapdf");
    var hybridLimits = CreateHybridReadLimits();
    var hybrid = new HybridInvoiceReader(new QpdfHybridBackend(qpdfPath, work, hybridTimeout),
        new VeraPdfValidator(veraPdfPath, validatorWork, hybridTimeout, selection.Level, Math.Max(50_000_000, hybridInputBytes)), hybridLimits, selection.Jurisdiction);
    var result = hybrid.Read(input.Bytes!);
    if (!result.Succeeded)
        return Results.UnprocessableEntity(new
        {
            result.Issues,
            result.PdfA
        });
    return Results.File(result.Xml!, "application/xml", "invoice.xml");
});

invoices.MapPost("/inspect", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    var input = await ReadBoundedAsync(request, cancellationToken, modelInputBytes);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    var result = explicitModelLimit ? sdk.Read(input.Bytes!, modelLimits) : sdk.Read(input.Bytes!);
    if (!result.Succeeded)
        return Results.UnprocessableEntity(new
        {
            result.Issues,
            result.UnsupportedPaths
        });
    return Results.Ok(new
    {
        result.Document,
        result.UnsupportedPaths,
        result.Issues
    });
});

invoices.MapPost("/france/{operation}", async (HttpRequest request, string operation, CancellationToken cancellationToken) =>
{
    if (operation is not ("invoice" or "cdar" or "transaction-reporting" or "payment-reporting")) return Results.NotFound();
    var selectedWorker = operation == "invoice" ? frenchInvoiceWorker : frenchWorker;
    var selectedRoot = operation == "invoice" ? frenchInvoiceRoot : frenchPackageRoot;
    var selectedVersion = operation == "invoice" ? frenchInvoiceVersion : frenchVersion;
    if (selectedWorker is null) return Results.Problem(statusCode: 503, title: "French isolated validation is not configured.");
    if (!request.HasJsonContentType()) return Results.Problem(statusCode: 415, title: "Expected application/json.");
    var input = await ReadBoundedAsync(request, cancellationToken, ApiLimits.MaxRequestBytes);
    if (input.Error is not null) return ProblemFor(input.Error);
    try
    {
        using var document = JsonDocument.Parse(input.Bytes!, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !UniqueJsonProperties(root)) return Results.BadRequest(new { error = "Invalid or duplicate JSON fields." });
        foreach (var p in root.EnumerateObject())
            if (p.Name is not ("xml" or "context" or "controlDate" or "schemaDate")) return Results.BadRequest(new { error = "Unknown request field." });
        if (!root.TryGetProperty("xml", out var xmlProperty) || xmlProperty.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("context", out var context) || context.ValueKind != JsonValueKind.Object)
            return Results.BadRequest(new { error = "Base64 XML and a context object are required." });
        foreach (var item in context.EnumerateObject().Where(p => p.Name.Equals("transitionEvidence", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Object))
        foreach (var positions in item.Value.EnumerateObject().Where(p => p.Name.Equals("priorByReference", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Object))
        foreach (var entry in positions.Value.EnumerateObject())
            if (!int.TryParse(entry.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var position) ||
                position <= 0 || entry.Name != position.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return Results.BadRequest(new { error = "Invalid transition reference position." });
        foreach (var field in context.EnumerateObject())
            if (field.Name.Equals("schema", StringComparison.OrdinalIgnoreCase) || field.Name.Equals("codeLists", StringComparison.OrdinalIgnoreCase) || field.Name.Equals("inputLimits", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { error = "Artifacts and resource limits are configured by the host." });
        if (operation == "invoice" && (!context.TryGetProperty("processedAsB2CInternational", out var processing) || processing.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
            return Results.BadRequest(new { error = "Invoice processing context is required." });
        if (operation == "invoice" && !EInvoice.SDK.France.FrenchInvoice15ApiContext.HasUnambiguousEvidenceJson(context))
            return Results.BadRequest(new { error = "Invalid invoice evidence positions." });
        if (operation == "cdar" && (!context.TryGetProperty("addressedToPublicPlatform", out var recipient) || recipient.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
            return Results.BadRequest(new { error = "CDAR recipient context is required." });
        DateOnly? controlDate = null, schemaDate = null;
        if (root.TryGetProperty("controlDate", out var control))
        {
            if (control.ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(control.GetString(), "yyyy-MM-dd", out var parsed)) return Results.BadRequest(new { error = "Invalid control date." });
            controlDate = parsed;
        }
        if ((operation is "transaction-reporting" or "payment-reporting") && controlDate is null) return Results.BadRequest(new { error = "Control date is required." });
        if ((operation is "invoice" or "cdar") && controlDate is not null) return Results.BadRequest(new { error = "Control date applies only to reporting." });
        if (root.TryGetProperty("schemaDate", out var schemaValue))
        {
            if (schemaValue.ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(schemaValue.GetString(), "yyyy-MM-dd", out var parsed)) return Results.BadRequest(new { error = "Invalid schema date." });
            schemaDate = parsed;
        }
        if (schemaDate is not null && !(operation == "invoice" ? frenchInvoiceSchemaConfigured : operation == "cdar" ? frenchCdarSchemaConfigured : frenchReportingSchemaConfigured))
            return Results.BadRequest(new { error = "Schema date requires a configured schema." });
        var metadata = JsonSerializer.Serialize(new { controlDate, schemaDate, context }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (Encoding.UTF8.GetByteCount(metadata) > 8192) return Results.Problem(statusCode: 413, title: "French context exceeds byte limit.");
        var contextOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            MaxDepth = 32,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
        };
        _ = operation switch
        {
            "invoice" => (object?)context.Deserialize<EInvoice.SDK.France.FrenchInvoice15ApiContext>(contextOptions),
            "cdar" => context.Deserialize<EInvoice.SDK.France.FrenchCdar15Context>(contextOptions),
            "transaction-reporting" => context.Deserialize<EInvoice.SDK.France.FrenchTransactionReporting15Context>(contextOptions),
            _ => context.Deserialize<EInvoice.SDK.France.FrenchPaymentReporting15Context>(contextOptions)
        } ?? throw new JsonException("Missing French context.");
        var xml = xmlProperty.GetBytesFromBase64();
        if (xml.Length > selectedWorker.InputLimits.MaxBytes) return Results.Problem(statusCode: 413, title: "XML input exceeds byte limit.");
        var result = await selectedWorker.ValidateFrenchAsync(xml, selectedRoot!, selectedVersion!, operation, metadata, cancellationToken);
        if (result.SupplementaryResult is not { } supplementary) return Results.Problem(statusCode: 503, title: "French isolated validation did not complete.");
        return Results.Ok(supplementary);
    }
    catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
    { return Results.BadRequest(new { error = "Invalid French validation request." }); }
});

(string, string, Func<byte[], CancellationToken, Task<Result>>) CaptureValidation()
{
    var active = activationManager?.Capture().Authorization;
    var version = active?.Version ?? ruleVersion;
    var digest = active?.ManifestSha256 ?? initialPackage.ManifestSha256;
    async Task<Result> Verify(byte[] xml, CancellationToken token)
    {
        if (active != null)
            return (await activatedValidator!.ValidateWithExpectedContextAsync(xml, active,
                ValidationEngineIdentity.Current, token)).Result;
        return isolatedValidator == null ? sdk.Validate(xml, version) :
            await isolatedValidator.ValidateWithExpectedContextAsync(xml, packageRoot, version, digest,
                ValidationEngineIdentity.Current, token);
    }
    return (version, digest, Verify);
}

if (Environment.GetEnvironmentVariable("EINVOICE_KOSIT_JAR") is { Length: > 0 } kositJar)
{
    if (mode == "production") throw new InvalidOperationException("Run the optional Java adapter on a separate local host.");
    static string Setting(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value : throw new InvalidOperationException($"Missing {name}.");
    var engine = new EInvoice.KoSIT.KositValidator(Setting("EINVOICE_KOSIT_JAVA"), kositJar,
        Setting("EINVOICE_KOSIT_ZIP"), Setting("EINVOICE_KOSIT_WORK"));
    invoices.MapPost("/kosit", async Task<IResult> (HttpRequest request, string? format, CancellationToken ct) =>
    {
        if (!HasXmlContentType(request)) return Results.StatusCode(415);
        if (format is not (null or "html" or "xml")) return Results.BadRequest();
        var input = await ReadBoundedAsync(request, ct, 8_000_000);
        if (input.Error != null) return ProblemFor(input.Error);
        try
        {
            var report = await engine.ValidateAsync(input.Bytes!, ct);
            request.HttpContext.Response.Headers["X-KoSIT-Decision"] = report.Accepted ? "accept" : "reject";
            return format == "html" ? Results.File(Encoding.UTF8.GetBytes(report.Html), "text/html", "report.html") :
                Results.File(report.Xml, "application/xml", "report.xml");
        }
        catch (System.Xml.XmlException) { return Results.BadRequest(); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or InvalidOperationException or
            InvalidDataException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            return Results.Problem(statusCode: 503, title: "KoSIT assessment unavailable.");
        }
    });
}

invoices.MapPost("/repair", async Task<IResult> (HttpRequest request, string? select, string? sourceSha256,
    string? manifestSha256, CancellationToken ct) =>
{
    if (!HasXmlContentType(request)) return Results.StatusCode(415);
    var input = await ReadBoundedAsync(request, ct, 8_000_000);
    if (input.Error != null) return ProblemFor(input.Error);
    var (version, digest, verify) = CaptureValidation();
    var module = new EInvoice.Repair.InvoiceRepair(version, digest, verify);
    try
    {
        var selected = select?.Split(',') ?? [];
        var result = await module.RunAsync(input.Bytes!, selected, sourceSha256, manifestSha256, ct);
        return Results.Json(result, statusCode: result.Validation.Outcome == "incomplete" ? 503 :
            selected.Length > 0 && result.Xml == null ? 422 : 200);
    }
    catch (InvalidDataException ex) { return Results.Problem(statusCode: 422, title: ex.Message); }
});

invoices.MapPost("/validate-batch", async Task<IResult> (HttpRequest request, ValidationJobs jobs, CancellationToken ct) =>
{
    if (!request.HasJsonContentType()) return Results.StatusCode(415);
    var input = await ReadBoundedAsync(request, ct, 8_000_000);
    if (input.Error != null) return ProblemFor(input.Error);
    var (version, digest, verify) = CaptureValidation();
    return jobs.Submit(input.Bytes!, version, digest, (doc, token) => verify(doc.Xml, token), request.Headers["Prefer"] == "respond-async");
});
invoices.MapGet("/validation-jobs/{id:guid}", (Guid id, ValidationJobs jobs) => jobs.Read(id));

invoices.MapPost("/validate", async (HttpRequest request, bool? explainAmounts, string? language, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    var input = await ReadBoundedAsync(request, cancellationToken, validationInputBytes);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    Result result;
    RuleActivationAuthorization? usedAuthorization = null;
    try
    {
        if (activatedValidator is not null)
        {
            var validated = explainAmounts == true
                ? await activatedValidator.ValidateWithCalculationsAsync(input.Bytes!, cancellationToken)
                : await activatedValidator.ValidateWithContextAsync(input.Bytes!, cancellationToken);
            result = validated.Result;
            usedAuthorization = validated.Authorization;
        }
        else
            result = isolatedValidator is null
                ? sdk.Validate(input.Bytes!, ruleVersion)
                : explainAmounts == true
                    ? await isolatedValidator.ValidateWithCalculationsAsync(input.Bytes!, packageRoot, ruleVersion, cancellationToken)
                    : await isolatedValidator.ValidateAsync(input.Bytes!, packageRoot, ruleVersion, cancellationToken);
    }
    catch (Exception ex) when (activatedValidator is not null && ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
    {
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Authorized rule snapshot is unavailable.");
    }
    metrics.RecordValidation(result.Complete, result.IsValid);
    Guid? operationId = null;
    if (webhookOutbox is not null)
    {
        operationId = Guid.NewGuid();
        try
        {
            await webhookOutbox.EnqueueAsync(new WebhookEvent(operationId.Value, result.Complete ? "invoice.validation.completed" : "invoice.validation.incomplete", DateTimeOffset.UtcNow, operationId.Value.ToString("D")), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            metrics.RecordWebhookError();
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Webhook queue is unavailable or full.");
        }
    }
    return Results.Ok(new
    {
        result.Complete,
        result.IsValid,
        result.Outcome,
        ruleVersion = usedAuthorization?.Version ?? ruleVersion,
        ruleManifestSha256 = usedAuthorization?.ManifestSha256 ?? (isolatedValidator is null ? initialPackage.ManifestSha256 : null),
        ruleActivationSequence = usedAuthorization?.Sequence,
        result.Issues,
        guidance = DiagnosticGuidance.Report(result, language ?? "en"),
        calculations = explainAmounts != true ? null : activatedValidator is null && isolatedValidator is null
            ? (object)InvoiceXml.ExplainCalculations(input.Bytes!, result) : result.SupplementaryResult,
        operationId
    });
});

invoices.MapPost("/convert", async (HttpRequest request, string target, bool? allowLossy, string? format, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    if (!Enum.GetNames<InvoiceSyntax>().Contains(target, StringComparer.OrdinalIgnoreCase) ||
        !Enum.TryParse<InvoiceSyntax>(target, ignoreCase: true, out var syntax))
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown target syntax.", detail: "Use UblInvoice, UblCreditNote, or CrossIndustryInvoice.");
    var input = await ReadBoundedAsync(request, cancellationToken, modelInputBytes);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    if (format is not null && !format.Equals("xml", StringComparison.OrdinalIgnoreCase) && !format.Equals("json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown response format.", detail: "Use xml or json.");
    var result = explicitModelLimit ? InvoiceConverter.Convert(input.Bytes!, syntax, allowLossy ?? false, modelLimits)
        : InvoiceConverter.Convert(input.Bytes!, syntax, allowLossy ?? false);
    if (!result.Succeeded)
        return Results.UnprocessableEntity(new
        {
            result.Losses,
            result.Issues
        });
    if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        return Results.Ok(new { xml = result.Xml!, result.Losses, result.Issues });
    return Results.File(result.Xml!, "application/xml", "invoice.xml");
});

var edifact96Path = Environment.GetEnvironmentVariable("EINVOICE_EDIFACT_D96A_ARCHIVE");
var edifact22Path = Environment.GetEnvironmentVariable("EINVOICE_EDIFACT_D22A_ARCHIVE");
if ((!string.IsNullOrEmpty(edifact96Path) && !Path.IsPathFullyQualified(edifact96Path)) ||
    (!string.IsNullOrEmpty(edifact22Path) && !Path.IsPathFullyQualified(edifact22Path)))
    throw new InvalidOperationException("EDIFACT directory archive paths must be absolute.");
var edifact96 = string.IsNullOrEmpty(edifact96Path) ? null : EdifactDirectoryRules.Load(edifact96Path, EdifactDirectory.D96A);
var edifact22 = string.IsNullOrEmpty(edifact22Path) ? null : EdifactDirectoryRules.Load(edifact22Path, EdifactDirectory.D22A);
// Operator configuration is loaded once at startup; request data never selects server files or hashes.
static EdifactExternalCodeList[] LoadEdifactCodeLists(string variable, EdifactDirectory directory)
{
    var configuration = Environment.GetEnvironmentVariable(variable);
    if (string.IsNullOrEmpty(configuration)) return [];
    if (configuration.Length > 32768) throw new InvalidOperationException("EDIFACT external code-list configuration is too large.");
    using var json = JsonDocument.Parse(configuration, new JsonDocumentOptions { MaxDepth = 4 });
    if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > 256)
        throw new InvalidOperationException("EDIFACT external code-list configuration must be an array of [absolute path, trusted SHA-256] pairs.");
    var lists = new List<EdifactExternalCodeList>();
    foreach (var pair in json.RootElement.EnumerateArray())
    {
        if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 ||
            pair[0].ValueKind != JsonValueKind.String || pair[1].ValueKind != JsonValueKind.String ||
            pair[0].GetString() is not { Length: > 0 } path || !Path.IsPathFullyQualified(path) ||
            pair[1].GetString() is not { Length: > 0 } hash)
            throw new InvalidOperationException("Invalid EDIFACT external code-list path or hash configuration.");
        var list = EdifactExternalCodeList.Load(path, hash);
        if (list.Directory != directory || lists.Any(x => x.ElementId == list.ElementId && x.CodeList == list.CodeList && x.Agency == list.Agency))
            throw new InvalidOperationException("EDIFACT external code-list identities must be unique and match the configured directory.");
        lists.Add(list);
    }
    return lists.ToArray();
}
var edifact96Lists = LoadEdifactCodeLists("EINVOICE_EDIFACT_D96A_CODE_LISTS", EdifactDirectory.D96A);
var edifact22Lists = LoadEdifactCodeLists("EINVOICE_EDIFACT_D22A_CODE_LISTS", EdifactDirectory.D22A);

invoices.MapGet("/capabilities", () =>
{
    RuleActivationAuthorization? active;
    try { active = activationManager?.Capture().Authorization; }
    catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
    { return Results.Problem(statusCode: 503, title: "Authorized rule snapshot is unavailable."); }
    var capabilities = sdk.GetCapabilities();
    var profiles = active is null
        ? capabilities.Profiles.Where(p => string.Equals(p.Version, ruleVersion, StringComparison.Ordinal)).ToArray()
        : new[] { new ProfileRuleRegistration(active.Profile, active.Version, false) };
    var hybridBase = qpdfPath is not null && veraPdfPath is not null && hybridWorkPath is not null;
    var directories = new List<string>();
    if (edifact96 is not null) directories.Add("D96A");
    if (edifact22 is not null) directories.Add("D22A");
    return Results.Ok(new
    {
        jsonContractVersions = capabilities.JsonContractVersions,
        xmlSyntaxes = capabilities.InvoiceSyntaxes,
        inputFormats = capabilities.InputFormats.Append("edifact"),
        outputFormats = capabilities.OutputFormats.Append("edifact"),
        profiles = profiles.Select(p => new { syntax = p.Identity.Syntax.ToString(), specificationId = p.Identity.SpecificationId,
            processId = p.Identity.ProcessId, p.Version, p.IgnoreProcessId }),
        profileSnapshot = active is null ? "startup" : "authorized-active",
        ruleVersion = active?.Version ?? ruleVersion,
        ruleManifestSha256 = active?.ManifestSha256,
        ruleActivationSequence = active?.Sequence,
        hybridExtractionConfigured = hybridBase,
        existingPdfEmbeddingConfigured = hybridBase,
        hybridIssuanceConfigured = hybridBase && hybridIcc is not null && hybridFont is not null,
        existingPdfConversionConfigured = hybridBase && hybridIcc is not null && ghostscriptPath is not null && pdfTextPath is not null,
        hybridComparisonConfigured = hybridBase && pdfTextPath is not null,
        pdfA3Levels = capabilities.PdfA3Levels,
        hybridJurisdictions = capabilities.HybridJurisdictions,
        edifactDirectoriesConfigured = directories,
        durableIdempotencyConfigured = idempotency is not null,
        sharedIdempotencyConfigured = idempotency is not null,
        batchXmlIssuance = true,
        offlineAssetProvisioning = false,
        offlineRuntimeProfiles = false,
        htmlRendering = true,
        hybridHtmlRenderingConfigured = hybridBase,
        transport = Array.Empty<string>()
    });
});

invoices.MapPost("/edifact/directory-check", async (HttpRequest request, string directory, CancellationToken cancellationToken) =>
{
    if (!HasEdifactContentType(request)) return Results.Problem(statusCode: 415, title: "Expected application/edifact or application/octet-stream.");
    if (!Enum.TryParse<EdifactDirectory>(directory, true, out var selected) || selected is not (EdifactDirectory.D96A or EdifactDirectory.D22A or EdifactDirectory.D01B))
        return Results.BadRequest(new { error = "Unsupported directory." });
    if (selected == EdifactDirectory.D01B)
    {
        var eancomInput = await ReadBoundedAsync(request, cancellationToken);
        if (eancomInput.Error is not null) return ProblemFor(eancomInput.Error);
        var rawEancom = EdifactRaw.Read(eancomInput.Bytes!);
        var eancom = rawEancom.Message?.MessageType == "ORDERS" ? EdifactOrders.ValidateEancom(eancomInput.Bytes!) : EdifactInvoic.ValidateEancom(eancomInput.Bytes!);
        return eancom.SubsetMatches ? Results.Ok(eancom) : Results.UnprocessableEntity(eancom);
    }
    var rules = selected == EdifactDirectory.D96A ? edifact96 : edifact22;
    if (rules is null) return Results.Problem(statusCode: 503, title: "Directory archive is not configured.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = rules.Validate(input.Bytes!, selected == EdifactDirectory.D96A ? edifact96Lists : edifact22Lists);
    return result.Issues.Any(x => x.Severity == "error") ? Results.UnprocessableEntity(result) : Results.Ok(result);
});

invoices.MapGet("/edifact/profiles", () => Results.Ok(EdifactProfiles.Supported));

invoices.MapPost("/edifact/{kind}/read", async (HttpRequest request, string kind, CancellationToken cancellationToken) =>
{
    if (kind is not ("invoice" or "order" or "raw")) return Results.BadRequest(new { error = "Use invoice, order or raw." });
    if (!HasEdifactContentType(request)) return Results.Problem(statusCode: 415, title: "Expected application/edifact or application/octet-stream.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    if (kind == "invoice")
    {
        var parsed = EdifactInvoic.Read(input.Bytes!);
        return parsed.Succeeded ? Results.Ok(parsed) : Results.UnprocessableEntity(parsed);
    }
    if (kind == "order")
    {
        var order = EdifactOrders.Read(input.Bytes!);
        return order.Succeeded ? Results.Ok(order) : Results.UnprocessableEntity(order);
    }
    var raw = EdifactRaw.Read(input.Bytes!);
    return raw.Succeeded ? Results.Ok(raw) : Results.UnprocessableEntity(raw);
});

invoices.MapPost("/edifact/{kind}/write", async (HttpRequest request, string kind, CancellationToken cancellationToken) =>
{
    if (kind is not ("invoice" or "order" or "raw")) return Results.BadRequest(new { error = "Use invoice, order or raw." });
    if (!request.HasJsonContentType()) return Results.Problem(statusCode: 415, title: "Expected application/json.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    try
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { MaxDepth = 64 };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
        EdifactWriteResult result;
        if (kind == "invoice")
        {
            var body = JsonSerializer.Deserialize<EdifactInvoiceWriteRequest>(input.Bytes!, options);
            if (body?.Document is null || body.Envelope is null) return Results.BadRequest(new { error = "Document and envelope are required." });
            result = EdifactInvoic.Write(body.Document, body.Envelope, body.AllowLossy);
        }
        else if (kind == "order")
        {
            var body = JsonSerializer.Deserialize<EdifactOrderWriteRequest>(input.Bytes!, options);
            if (body?.Order is null || body.Envelope is null) return Results.BadRequest(new { error = "Order and envelope are required." });
            result = EdifactOrders.Write(body.Order, body.Envelope, body.AllowLossy);
        }
        else
        {
            var body = JsonSerializer.Deserialize<EdifactMessage>(input.Bytes!, options);
            if (body is null) return Results.BadRequest(new { error = "Interchange is required." });
            result = EdifactRaw.Write(body);
        }
        return result.Succeeded ? Results.Ok(result) : Results.UnprocessableEntity(result);
    }
    catch (JsonException) { return Results.BadRequest(new { error = "Invalid JSON request." }); }
});

invoices.MapPost("/edifact/from-xml", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!request.HasJsonContentType()) return Results.Problem(statusCode: 415, title: "Expected application/json.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    try
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { MaxDepth = 64 };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
        var body = JsonSerializer.Deserialize<EdifactXmlWriteRequest>(input.Bytes!, options);
        if (body?.Xml is null || body.Envelope is null) return Results.BadRequest(new { error = "XML and envelope are required." });
        var result = EdifactConversion.FromXml(body.Xml, body.Envelope, body.AllowLossy);
        return result.Succeeded ? Results.Ok(result) : Results.UnprocessableEntity(result);
    }
    catch (JsonException) { return Results.BadRequest(new { error = "Invalid JSON request." }); }
});

invoices.MapPost("/edifact/to-xml", async (HttpRequest request, string target, bool? allowLossy, CancellationToken cancellationToken) =>
{
    if (!HasEdifactContentType(request)) return Results.Problem(statusCode: 415, title: "Expected application/edifact or application/octet-stream.");
    if (!Enum.TryParse<InvoiceSyntax>(target, true, out var syntax) || syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice))
        return Results.BadRequest(new { error = "Unsupported XML target." });
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = EdifactConversion.ToXml(input.Bytes!, syntax, allowLossy ?? false);
    return result.Succeeded ? Results.Ok(result) : Results.UnprocessableEntity(result);
});

if (Environment.GetEnvironmentVariable("EINVOICE_ROUTE_INVENTORY") is { Length: > 0 } inventory)
{
    var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
        .OfType<RouteEndpoint>().SelectMany(endpoint =>
            (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? Array.Empty<string>())
            .Select(method => method + " " + endpoint.RoutePattern.RawText)).Order(StringComparer.Ordinal);
    File.WriteAllText(inventory, System.Text.Json.JsonSerializer.Serialize(new
    {
        endpoints, regions = NationalOptions.RegionNames.Order(StringComparer.Ordinal)
    }));
}
app.Run();

static long ReadWorkerLimit(string variable, long defaultValue, long minimum, long maximum)
{
    var setting = Environment.GetEnvironmentVariable(variable);
    if (setting is null)
    {
        if (defaultValue < minimum || defaultValue > maximum)
            throw new InvalidOperationException($"The default {variable} exceeds the configured worker limit.");
        return defaultValue;
    }
    if (!long.TryParse(setting, out var value) || value < minimum || value > maximum)
        throw new InvalidOperationException($"{variable} must be between {minimum} and {maximum}.");
    return value;
}

static bool HasEdifactContentType(HttpRequest request)
{
    var mediaType = request.ContentType?.Split(';', 2)[0].Trim();
    return string.Equals(mediaType, "application/edifact", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase);
}

static bool HasXmlContentType(HttpRequest request)
{
    var value = request.ContentType;
    if (value is null)
        return false;
    var mediaType = value.Split(';', 2)[0].Trim();
    return mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
        || mediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase)
        || mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
            && mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase);
}

static bool UniqueJsonProperties(JsonElement element)
{
    if (element.ValueKind == JsonValueKind.Object)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
            if (!seen.Add(property.Name) || !UniqueJsonProperties(property.Value)) return false;
    }
    else if (element.ValueKind == JsonValueKind.Array)
        foreach (var item in element.EnumerateArray()) if (!UniqueJsonProperties(item)) return false;
    return true;
}

static async Task<(byte[]? Bytes, string? Error)> ReadBoundedAsync(HttpRequest request, CancellationToken cancellationToken, int limit = ApiLimits.MaxRequestBytes)
{
    if (request.ContentLength > limit)
        return (null, $"Request body exceeds the {limit}-byte limit.");
    await using var output = new MemoryStream();
    var buffer = new byte[64 * 1024];
    while (true)
    {
        var read = await request.Body.ReadAsync(buffer, cancellationToken);
        if (read == 0)
            break;
        if (output.Length + read > limit)
            return (null, $"Request body exceeds the {limit}-byte limit.");
        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
    }
    return (output.ToArray(), null);
}

static IResult ProblemFor(string message) => Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Request body is too large.", detail: message);

static async Task<IResult> ExecuteIssuanceAsync(HttpRequest request, byte[] input, string operation, string contentType,
    string filename, FileIssuanceIdempotency? store, Func<Task<(byte[]? Content, IResult? Error)>> issue, CancellationToken cancellationToken,
    Func<SharedIssuanceContext>? captureSharedContext = null, Func<SharedIssuanceContext, byte[]>? sharedFingerprint = null)
{
    var hasMode = request.Headers.TryGetValue("Idempotency-Mode", out var modes);
    if (hasMode && (modes.Count != 1 || modes[0] != "shared-v1" || !request.Headers.ContainsKey("Idempotency-Key")))
        return Results.Problem(statusCode: 400, title: "Shared idempotency requires one key and mode shared-v1.");
    if (!request.Headers.TryGetValue("Idempotency-Key", out var keys))
    {
        var direct = await issue();
        return direct.Error ?? Results.File(direct.Content!, contentType, filename);
    }
    if (keys.Count != 1 || string.IsNullOrEmpty(keys[0]))
        return Results.Problem(statusCode: 400, title: "Exactly one idempotency key is required.");
    if (store is null) return Results.Problem(statusCode: 503, title: "Idempotency storage is not configured.");
    IResult? failure = null;
    try
    {
        if (hasMode)
        {
            if (captureSharedContext is null) return Results.Problem(statusCode: 503, title: "Shared idempotency is unavailable for this operation.");
            SharedIssuanceContext Capture()
            {
                try { return captureSharedContext!(); }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
                { throw new InvalidOperationException("Shared validation context is unavailable.", ex); }
            }
            var context = Capture();
            request.HttpContext.Items["shared-issuance-context"] = context;
            var fingerprint = sharedFingerprint is null ? SharedIssuanceIdempotency.Fingerprint(context, operation, [], input) : sharedFingerprint(context);
            var shared = await SharedIssuanceIdempotency.ExecuteAsync(store, keys[0]!, fingerprint, async _ =>
            {
                var generated = await issue();
                failure = generated.Error;
                if (generated.Content is null) return null;
                var diagnostic = request.HttpContext.Items["shared-issuance-diagnostic"] as string ?? throw new InvalidDataException("Missing shared issuance diagnostic.");
                var exit = request.HttpContext.Items["shared-issuance-exit"] is int code ? code : 0;
                return new SharedIssuanceArtifact(generated.Content, diagnostic, exit);
            }, _ =>
            {
                if (Capture() != context) throw new InvalidOperationException("Shared validation context changed.");
                return Task.CompletedTask;
            }, cancellationToken);
            if (failure is not null) return failure;
            if (shared.Artifact is null) return Results.Problem(statusCode: 503, title: "Invoice issuance did not produce output.");
            request.HttpContext.Response.Headers["Idempotency-Replayed"] = shared.Replayed ? "true" : "false";
            return Results.File(shared.Artifact.Content, contentType, filename);
        }
        var outcome = await store.ExecuteAsync(keys[0]!, operation, input, async _ =>
        {
            var generated = await issue();
            failure = generated.Error;
            return generated.Content;
        }, cancellationToken);
        if (failure is not null) return failure;
        if (outcome.Content is null) return Results.Problem(statusCode: 503, title: "Invoice issuance did not produce output.");
        request.HttpContext.Response.Headers["Idempotency-Replayed"] = outcome.Replayed ? "true" : "false";
        return Results.File(outcome.Content, contentType, filename);
    }
    catch (IdempotencyConflictException) { return Results.Problem(statusCode: 409, title: "The idempotency key was used for a different request."); }
    catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Invalid idempotency key or request."); }
    catch (JsonException) { return Results.Problem(statusCode: 400, title: "Invalid shared issuance input."); }
    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or CryptographicException)
    { return Results.Problem(statusCode: 503, title: "Idempotency storage or validation context is unavailable."); }
}

static byte[] ReadTrustedAsset(string path, int maximum)
{
    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (stream.Length <= 0 || stream.Length > maximum) throw new InvalidDataException("Hybrid asset exceeds its size limit or is empty.");
    var data = new byte[checked((int)stream.Length)];
    stream.ReadExactly(data);
    if (stream.ReadByte() != -1) throw new InvalidDataException("Hybrid asset changed while reading.");
    return data;
}

public partial class Program
{
}

internal static class ApiLimits
{
    public const int MaxRequestBytes = 40_000_000;
}
