// Handles a framed validation request in an isolated worker process.

using System.Buffers.Binary;
using System.Text.Json;
using EInvoice.Validation;

// One framed request per process; no network endpoint and no invoice data in argv.
var input = Console.OpenStandardInput();
var output = Console.OpenStandardOutput();
try
{
    // Windows may replace TMP/TEMP with the AppContainer profile directory while
    // constructing the child process. Restore the host-provisioned per-job path
    // before loading rules or processing untrusted input.
    var scratch = Environment.GetEnvironmentVariable("EINVOICE_WORKER_SCRATCH");
    if (OperatingSystem.IsWindows() && scratch is not null)
    {
        if (!Path.IsPathFullyQualified(scratch) || !Directory.Exists(scratch))
            throw new InvalidDataException("Invalid worker scratch directory");
        Environment.SetEnvironmentVariable("TMP", scratch);
        Environment.SetEnvironmentVariable("TEMP", scratch);
    }
    var header = new byte[4];
    await input.ReadExactlyAsync(header);
    int metadataLength = BinaryPrimitives.ReadInt32BigEndian(header);
    if (metadataLength is <= 0 or > 16_384)
        throw new InvalidDataException("Invalid metadata length");
    var metadata = new byte[metadataLength];
    await input.ReadExactlyAsync(metadata);
    var request = JsonSerializer.Deserialize<ValidationWorkerRequest>(metadata) ?? throw new InvalidDataException("Missing request");
    var inputLimits = request.InputLimits ?? new XmlInputLimits();
    if (string.IsNullOrWhiteSpace(request.PackageRoot) || !Path.IsPathFullyQualified(request.PackageRoot) ||
       string.IsNullOrWhiteSpace(request.Version) || inputLimits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes ||
       inputLimits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes ||
       inputLimits.MaxNodes is < 1 or > XmlInputLimits.HardMaxNodes || inputLimits.MaxDepth is < 1 or > XmlInputLimits.HardMaxDepth ||
       request.XmlLength < 0 || request.XmlLength > inputLimits.MaxBytes)
        throw new InvalidDataException("Invalid request");
    var xml = new byte[request.XmlLength];
    await input.ReadExactlyAsync(xml);
    var required = Environment.GetEnvironmentVariable("EINVOICE_WORKER_RULE_TRUST_REQUIRED");
    var publicKey = Environment.GetEnvironmentVariable("EINVOICE_WORKER_RULE_PUBLIC_KEY");
    var signature = Environment.GetEnvironmentVariable("EINVOICE_WORKER_RULE_SIGNATURE");
    LoadedRulePackage package;
    if (required == "true")
    {
        if (string.IsNullOrEmpty(publicKey) || string.IsNullOrEmpty(signature))
            throw new InvalidDataException("Missing trusted rule signature configuration");
        package = new SignedRuleTrust(Convert.FromBase64String(publicKey), Convert.FromBase64String(signature)).LoadWithIdentity(request.PackageRoot);
    }
    else
    {
        if (required is not null || publicKey is not null || signature is not null)
            throw new InvalidDataException("Invalid trusted rule configuration");
        package = PortableRulePackage.LoadWithIdentity(request.PackageRoot);
    }
    if (request.ExpectedManifestSha256 is not null &&
        !string.Equals(request.ExpectedManifestSha256, package.ManifestSha256, StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Rule manifest differs from the requested validation context");
    if (request.ExpectedEngineIdentity is not null && request.ExpectedEngineIdentity != ValidationEngineIdentity.Current)
        throw new InvalidDataException("Validation engine differs from the requested context");
    var registry = package.Registry;
    var engine = new SaxonSchematron(40_000_000, inputLimits);
    if (string.Equals(Environment.GetEnvironmentVariable("EINVOICE_PREWARM_RULES"), "true", StringComparison.OrdinalIgnoreCase))
        registry.Prewarm(engine);
    var validator = new Validator(engine, null, inputLimits);
    var result = request.FrenchOperation is null
        ? registry.Validate(xml, request.Version, validator)
        : FrenchWorker.Execute(request, package, xml, inputLimits, validator);
    if (request.ExplainAmounts && request.FrenchOperation == null)
        result = result with { SupplementaryResult = JsonSerializer.SerializeToElement(
            EInvoice.SDK.Invoices.InvoiceXml.ExplainCalculations(xml, result), new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
    await JsonSerializer.SerializeAsync(output, new ValidationWorkerResponse(result, null)
        { ManifestSha256 = request.ExpectedManifestSha256 is null ? null : package.ManifestSha256,
          EngineIdentity = request.ExpectedEngineIdentity is null ? null : ValidationEngineIdentity.Current });
    await output.FlushAsync();
    return 0;
}
catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or JsonException or UnauthorizedAccessException or System.Xml.XmlException or System.Xml.Schema.XmlSchemaException or System.Security.Cryptography.CryptographicException or FormatException)
{
    if (Environment.GetEnvironmentVariable("EINVOICE_WORKER_DEBUG_DIAGNOSTICS") == "1")
        await Console.Error.WriteLineAsync($"Worker failure: {e.GetType().Name}: {e.Message}");
    await JsonSerializer.SerializeAsync(output, new ValidationWorkerResponse(null, e.GetType().Name));
    await output.FlushAsync();
    return 1;
}
