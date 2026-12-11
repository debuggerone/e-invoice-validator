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

var apiKey = Environment.GetEnvironmentVariable("EINVOICE_API_KEY");
var packageRoot = Environment.GetEnvironmentVariable("EINVOICE_RULE_PACKAGE_PATH");
var ruleVersion = Environment.GetEnvironmentVariable("EINVOICE_RULE_VERSION");
if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(packageRoot) || string.IsNullOrWhiteSpace(ruleVersion))
    throw new InvalidOperationException("EINVOICE_API_KEY, EINVOICE_RULE_PACKAGE_PATH, and EINVOICE_RULE_VERSION must be configured.");

var mode = Environment.GetEnvironmentVariable("EINVOICE_TRUST_MODE") ?? "development";
if (mode is not ("production" or "development")) throw new InvalidOperationException("EINVOICE_TRUST_MODE must be production or development.");
var workerPath = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER");
var validationSizeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_VALIDATION_BYTES");
var validationInputBytes = ApiLimits.MaxRequestBytes;
if (validationSizeSetting is not null && (!int.TryParse(validationSizeSetting, out validationInputBytes) || validationInputBytes is < 1 or > XmlInputLimits.HardMaxBytes))
    throw new InvalidOperationException("EINVOICE_MAX_VALIDATION_BYTES must be between 1 and 100000000.");
if (validationInputBytes > ApiLimits.MaxRequestBytes && string.IsNullOrWhiteSpace(workerPath))
    throw new InvalidOperationException("Large validation requests require an isolated validation worker.");
var validationInputLimits = validationInputBytes > ApiLimits.MaxRequestBytes
    ? new XmlInputLimits(validationInputBytes, validationInputBytes)
    : new XmlInputLimits(validationInputBytes, Math.Min(validationInputBytes, 20_000_000));
var hybridSizeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_HYBRID_BYTES");
var hybridInputBytes = ApiLimits.MaxRequestBytes;
if (hybridSizeSetting is not null && (!int.TryParse(hybridSizeSetting, out hybridInputBytes) || hybridInputBytes is < 1 or > XmlInputLimits.HardMaxBytes))
    throw new InvalidOperationException("EINVOICE_MAX_HYBRID_BYTES must be between 1 and 100000000.");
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
var sdk = ruleTrust is null ? EInvoiceSdk.FromRulePackage(packageRoot) : new EInvoiceSdk(ruleTrust.Load(packageRoot));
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
    var packageKey = RSA.Create();
    packageKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(workerPublicKey), out _);
    var manager = new RuleActivationManager(activationScope!, new FileRuleActivationState(activationStatePath!, activationScope!), activationKey, packageKey, prewarmInProcess: false);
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
if (qpdfPath is not null || veraPdfPath is not null || hybridWorkPath is not null)
{
    if (string.IsNullOrWhiteSpace(qpdfPath) || string.IsNullOrWhiteSpace(veraPdfPath) || string.IsNullOrWhiteSpace(hybridWorkPath) ||
        !Path.IsPathFullyQualified(qpdfPath) || !Path.IsPathFullyQualified(veraPdfPath) || !Path.IsPathFullyQualified(hybridWorkPath))
        throw new InvalidOperationException("EINVOICE_QPDF_PATH, EINVOICE_VERAPDF_PATH and EINVOICE_HYBRID_WORK_PATH must all be absolute paths.");
}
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
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Math.Max(ApiLimits.MaxRequestBytes, Math.Max(validationInputBytes, hybridInputBytes)));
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
var app = builder.Build();
var metrics = app.Services.GetRequiredService<ApiMetrics>();
app.UseMiddleware<RequestAdmissionMiddleware>();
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
    return await next(context);
});

invoices.MapGet("/metrics", () => Results.Text(metrics.Render(), "text/plain; version=0.0.4; charset=utf-8"));

invoices.MapPost("/hybrid/extract", async (HttpRequest request, string? level, string? jurisdiction, CancellationToken cancellationToken) =>
{
    if (qpdfPath is null || veraPdfPath is null || hybridWorkPath is null)
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Hybrid invoice processing is not configured.");
    if (!string.Equals(request.ContentType?.Split(';', 2)[0].Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected a PDF document.");
    var selectedLevel = (level ?? "3b").ToLowerInvariant() switch
    {
        "3a" => PdfA3Level.A,
        "3b" => PdfA3Level.B,
        "3u" => PdfA3Level.U,
        _ => (PdfA3Level?)null
    };
    var selectedJurisdiction = (jurisdiction ?? "factur-x").ToLowerInvariant() switch
    {
        "factur-x" => HybridInvoiceJurisdiction.FacturX,
        "germany" => HybridInvoiceJurisdiction.Germany,
        _ => (HybridInvoiceJurisdiction?)null
    };
    if (selectedLevel is null || selectedJurisdiction is null)
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown PDF/A level or jurisdiction.");
    var input = await ReadBoundedAsync(request, cancellationToken, hybridInputBytes);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    var work = Path.Combine(hybridWorkPath, "qpdf");
    var validatorWork = Path.Combine(hybridWorkPath, "verapdf");
    var hybridLimits = hybridInputBytes > ApiLimits.MaxRequestBytes
        ? new HybridPdfLimits(hybridInputBytes, 32, hybridInputBytes, hybridInputBytes)
        {
            InvoiceXmlLimits = new InvoiceReadLimits(hybridInputBytes, hybridInputBytes, hybridInputBytes, hybridInputBytes)
        }
        : new HybridPdfLimits();
    var hybrid = new HybridInvoiceReader(new QpdfHybridBackend(qpdfPath, work),
        new VeraPdfValidator(veraPdfPath, validatorWork, null, selectedLevel.Value, Math.Max(50_000_000, hybridInputBytes)), hybridLimits, selectedJurisdiction.Value);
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
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    var result = sdk.Read(input.Bytes!);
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

invoices.MapPost("/validate", async (HttpRequest request, CancellationToken cancellationToken) =>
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
            var validated = await activatedValidator.ValidateWithContextAsync(input.Bytes!, cancellationToken);
            result = validated.Result;
            usedAuthorization = validated.Authorization;
        }
        else
            result = isolatedValidator is null
                ? sdk.Validate(input.Bytes!, ruleVersion)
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
        ruleManifestSha256 = usedAuthorization?.ManifestSha256,
        ruleActivationSequence = usedAuthorization?.Sequence,
        result.Issues,
        guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null),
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
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null)
        return ProblemFor(input.Error);
    if (format is not null && !format.Equals("xml", StringComparison.OrdinalIgnoreCase) && !format.Equals("json", StringComparison.OrdinalIgnoreCase))
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown response format.", detail: "Use xml or json.");
    var result = InvoiceConverter.Convert(input.Bytes!, syntax, allowLossy ?? false);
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

invoices.MapPost("/edifact/directory-check", async (HttpRequest request, string directory, CancellationToken cancellationToken) =>
{
    if (!HasEdifactContentType(request)) return Results.Problem(statusCode: 415, title: "Expected application/edifact or application/octet-stream.");
    if (!Enum.TryParse<EdifactDirectory>(directory, true, out var selected) || selected is not (EdifactDirectory.D96A or EdifactDirectory.D22A))
        return Results.BadRequest(new { error = "Unsupported directory." });
    var rules = selected == EdifactDirectory.D96A ? edifact96 : edifact22;
    if (rules is null) return Results.Problem(statusCode: 503, title: "Directory archive is not configured.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = rules.Validate(input.Bytes!);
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

public partial class Program
{
}

internal static class ApiLimits
{
    public const int MaxRequestBytes = 40_000_000;
}
