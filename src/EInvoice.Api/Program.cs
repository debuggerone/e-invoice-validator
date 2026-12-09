using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

var apiKey = Environment.GetEnvironmentVariable("EINVOICE_API_KEY");
var packageRoot = Environment.GetEnvironmentVariable("EINVOICE_RULE_PACKAGE_PATH");
var ruleVersion = Environment.GetEnvironmentVariable("EINVOICE_RULE_VERSION");
if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(packageRoot) || string.IsNullOrWhiteSpace(ruleVersion))
    throw new InvalidOperationException("EINVOICE_API_KEY, EINVOICE_RULE_PACKAGE_PATH, and EINVOICE_RULE_VERSION must be configured.");

var sdk = EInvoiceSdk.FromRulePackage(packageRoot);
var expectedKey = Encoding.UTF8.GetBytes(apiKey);
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = ApiLimits.MaxRequestBytes);
var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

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

invoices.MapPost("/inspect", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request)) return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = sdk.Read(input.Bytes!);
    if (!result.Succeeded)
        return Results.UnprocessableEntity(new { result.Issues, result.UnsupportedPaths });
    return Results.Ok(new { result.Document, result.UnsupportedPaths, result.Issues });
});

invoices.MapPost("/validate", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request)) return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = sdk.Validate(input.Bytes!, ruleVersion);
    return Results.Ok(new { result.Complete, result.IsValid, result.Issues });
});

invoices.MapPost("/convert", async (HttpRequest request, string target, bool? allowLossy, CancellationToken cancellationToken) =>
{
    if (!HasXmlContentType(request)) return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Expected an XML content type.");
    if (!Enum.GetNames<InvoiceSyntax>().Contains(target, StringComparer.OrdinalIgnoreCase) ||
        !Enum.TryParse<InvoiceSyntax>(target, ignoreCase: true, out var syntax))
        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown target syntax.", detail: "Use UblInvoice, UblCreditNote, or CrossIndustryInvoice.");
    var input = await ReadBoundedAsync(request, cancellationToken);
    if (input.Error is not null) return ProblemFor(input.Error);
    var result = InvoiceConverter.Convert(input.Bytes!, syntax, allowLossy ?? false);
    if (!result.Succeeded) return Results.UnprocessableEntity(new { result.Losses, result.Issues });
    return Results.File(result.Xml!, "application/xml; charset=utf-8", "invoice.xml");
});

app.Run();

static bool HasXmlContentType(HttpRequest request)
{
    var value = request.ContentType;
    if (value is null) return false;
    var mediaType = value.Split(';', 2)[0].Trim();
    return mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
        || mediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase)
        || mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
            && mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase);
}

static async Task<(byte[]? Bytes, string? Error)> ReadBoundedAsync(HttpRequest request, CancellationToken cancellationToken)
{
    if (request.ContentLength is > ApiLimits.MaxRequestBytes) return (null, "Request body exceeds the 40 MB limit.");
    await using var output = new MemoryStream();
    var buffer = new byte[64 * 1024];
    while (true)
    {
        var read = await request.Body.ReadAsync(buffer, cancellationToken);
        if (read == 0) break;
        if (output.Length + read > ApiLimits.MaxRequestBytes) return (null, "Request body exceeds the 40 MB limit.");
        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
    }
    return (output.ToArray(), null);
}

static IResult ProblemFor(string message) => Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Request body is too large.", detail: message);

public partial class Program { }

internal static class ApiLimits
{
    public const int MaxRequestBytes = 40_000_000;
}
