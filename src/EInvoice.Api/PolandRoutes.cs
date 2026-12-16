// Mounted under the existing authenticated invoice group. Transport requires a separate opt-in.
using EInvoice.Countries.Poland;
using EInvoice.KSeF;

internal static class PolandRoutes
{
    public static void Map(RouteGroupBuilder group, Func<HttpRequest, CancellationToken, Task<(byte[]? Bytes, string? Error)>> read)
    {
        var root = Environment.GetEnvironmentVariable("EINVOICE_POLAND_SCHEMAS");
        if (string.IsNullOrEmpty(root)) return;
        var schema = new Fa3(root);
        group.MapPost("/poland/{operation}", async Task<IResult> (string operation, HttpRequest request,
            bool? allowLossy, bool? originalOutsideKsef, string? originalKsefNumber, CancellationToken ct) =>
        {
            var input = await read(request, ct);
            if (input.Bytes == null) return Results.BadRequest();
            try
            {
                if (operation == "validate")
                {
                    var issues = schema.Validate(input.Bytes);
                    return Results.Json(new { valid = issues.Count == 0, issues }, statusCode: issues.Count == 0 ? 200 : 422);
                }
                var result = PolandOperations.Convert(schema, operation, input.Bytes,
                    new Fa3Options(allowLossy == true, originalOutsideKsef == true, originalKsefNumber));
                if (!result.Succeeded || result.Losses.Count != 0)
                    return Results.Json(result, statusCode: result.Succeeded ? 200 : 422);
                return Results.Bytes(result.Content!, operation == "json" ? "application/json" : "application/xml");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or System.Xml.XmlException or
                System.Text.Json.JsonException or FormatException or OverflowException or InvalidOperationException)
            {
                return Results.Problem(statusCode: 422, title: "Unable to map this invoice to the requested format.");
            }
        });
        if (Environment.GetEnvironmentVariable("EINVOICE_KSEF_ENABLE_HTTP") != "1") return;
        group.MapPost("/poland/ksef/{operation}", async Task<IResult> (string operation, HttpRequest request, CancellationToken ct) =>
        {
            var ids = request.Query["id"].Select(x => x ?? "").ToArray();
            var xml = operation == "send" ? (await read(request, ct)).Bytes : null;
            if (operation == "send" && (xml == null || schema.Validate(xml).Count != 0)) return Results.UnprocessableEntity();
            try
            {
                var response = await PolandOperations.ExchangeAsync(schema, operation, ids, xml, ct);
                return Results.Bytes(response, operation is "download" or "upo" ? "application/xml" : "application/json");
            }
            catch (SubmissionException ex)
            {
                return Results.Json(new { outcome = "reconcile", ex.Session, ex.Sha256 }, statusCode: 502);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
            {
                return Results.BadRequest();
            }
            catch (KsefException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                return Results.StatusCode(429);
            }
            catch (Exception) { return Results.Problem(statusCode: 502, title: "KSeF operation incomplete."); }
        });
    }
}
