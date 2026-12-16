// Opt-in offline routes inherit authentication, bounded reads and admission control.
using EInvoice.Countries.Italy;
using EInvoice.Countries.Switzerland;
using EInvoice.Countries.Austria;
using EInvoice.Countries.Denmark;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;
using EInvoice.Countries.Spain;
using EInvoice.Countries.Romania;
using EInvoice.Countries.Hungary;
using EInvoice.Erp;

internal static class NationalRoutes
{
    public static void Map(RouteGroupBuilder group, Func<HttpRequest, CancellationToken, Task<(byte[]? Bytes,string? Error)>> read,
        Func<byte[],HttpRequest,CancellationToken,Task<Result>>? validate,
        Func<byte[],HttpRequest,CancellationToken,Task<Result>>? domestic)
    {
        if (Environment.GetEnvironmentVariable("EINVOICE_AUSTRIA_SCHEMAS") is { Length: > 0 } at)
            Register("austria",new EbInterface(at));
        if (Environment.GetEnvironmentVariable("EINVOICE_SWISS_QR") == "1")
            group.MapPost("/switzerland/{operation}", async Task<IResult> (string operation, HttpRequest request, CancellationToken ct) =>
            {
                var input = await read(request,ct);
                if (input.Bytes == null) return Results.BadRequest();
                try
                {
                    var (content,type) = SwissQr.Process(operation,input.Bytes,key => request.Query[key].SingleOrDefault());
                    return Results.Bytes(content,type);
                }
                catch (Exception e) when (InvalidInput(e))
                {
                    return Results.Json(new { valid = false, error = "Invalid Swiss payment input." },statusCode:422);
                }
            });
        if (domestic != null)
            group.MapPost("/oioubl/from-json", async Task<IResult> (HttpRequest request, CancellationToken ct) =>
            {
                var input = await read(request,ct);
                if (input.Bytes == null) return Results.BadRequest();
                try
                {
                    var (check,xml) = await OioUbl.IssueAsync(InvoiceJson.Read(input.Bytes).Document,
                        request.Query["sellerHouse"].SingleOrDefault() ?? "",request.Query["buyerHouse"].SingleOrDefault() ?? "",
                        (document,token) => domestic(document,request,token),ct);
                    return xml != null ? Results.Bytes(xml,"application/xml") :
                        Results.Json(new { check.Outcome,check.Issues },statusCode:check.Outcome == "rejected" ? 422 : 503);
                }
                catch (Exception e) when (InvalidInput(e))
                {
                    return Results.Problem(statusCode:422,title:"Invalid domestic order data.");
                }
            });
        if (validate != null)
        {
            foreach (var country in NationalOptions.RegionNames)
            {
                var region = NationalOptions.Region(country)!;
                group.MapPost("/" + country + "/{operation}", async Task<IResult> (string operation, HttpRequest request,
                    bool? allowLossy, CancellationToken ct) =>
                {
                    var input = await read(request,ct);
                    if (input.Bytes == null) return Results.BadRequest();
                    try
                    {
                        var (check,output) = await region.ExecuteAsync(operation,input.Bytes,
                            (xml,token) => validate(xml,request,token),allowLossy == true,ct);
                        if (!check.IsValid || operation == "validate")
                            return Results.Json(new { valid = check.IsValid, check.Outcome, check.Issues },
                                statusCode:check.IsValid ? 200 : check.Outcome == "rejected" ? 422 : 503);
                        var marketWarnings = check.Issues.Where(i => i.Stage is "settlement" or "identifier").Select(i => i.Rule).OfType<string>().ToArray();
                        if (marketWarnings.Length > 0) request.HttpContext.Response.Headers["X-Invoice-Warnings"] = string.Join(",", marketWarnings);
                        if (output?.Content == null || output.Losses.Count != 0)
                            return Results.Json(output,statusCode:output?.Content == null ? 422 : 200);
                        return Results.Bytes(output.Content,operation == "json" ? "application/json" : "application/xml");
                    }
                    catch (Exception e) when (InvalidInput(e))
                    {
                        return Results.Json(new { valid = false, error = "Invalid regional invoice input." },statusCode:422);
                    }
                });
            }
        }
        static bool InvalidInput(Exception e) => e is ArgumentException or InvalidDataException or FormatException or
            OverflowException or System.Text.Json.JsonException or System.Xml.XmlException;

        if (Environment.GetEnvironmentVariable("EINVOICE_ROMANIA_SCHEMAS") is { Length: > 0 } ro)
            Register("romania",new RoFactura(ro));
        if (Environment.GetEnvironmentVariable("EINVOICE_SPAIN_SCHEMAS") is { Length: > 0 } es)
            Register("spain",new Facturae(es));
        if (Environment.GetEnvironmentVariable("EINVOICE_ITALY_SCHEMAS") is { Length: > 0 } it)
            Register("italy",new FatturaPa(it,version: Environment.GetEnvironmentVariable("EINVOICE_ITALY_VERSION") ?? "1.2.3"));
        if (Environment.GetEnvironmentVariable("EINVOICE_HUNGARY_SCHEMAS") is { Length: > 0 } hu)
            Register("hungary",new OnlineSzamla(hu));

        void Register(string country, NationalInvoice adapter)
        {
            group.MapPost("/" + country + "/{operation}", async Task<IResult> (string operation, HttpRequest request,
                bool? allowLossy, CancellationToken ct) =>
            {
                var input = await read(request,ct);
                if (input.Bytes == null) return Results.BadRequest();
                try
                {
                    if (operation == "validate")
                    {
                        var issues = adapter.Validate(input.Bytes);
                        return Results.Json(new { valid = issues.Count == 0, issues },statusCode: issues.Count == 0 ? 200 : 422);
                    }
                    var selected = operation is "from-json" or "from-xml" ?
                        NationalOptions.Configure(adapter,key => request.Query[key].SingleOrDefault()) : adapter;
                    var result = selected.Convert(operation,input.Bytes,allowLossy == true);
                    if (result.Content == null || result.Losses.Count != 0)
                        return Results.Json(result,statusCode: result.Content == null ? 422 : 200);
                    return Results.Bytes(result.Content,operation == "json" ? "application/json" : "application/xml");
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException or
                    FormatException or OverflowException or System.Text.Json.JsonException or System.Xml.XmlException)
                {
                    return Results.Problem(statusCode: 422,title: "Invalid document or national invoice parameters.");
                }
            });
        }
    }
}
