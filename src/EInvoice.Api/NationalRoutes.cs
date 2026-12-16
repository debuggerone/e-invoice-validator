// Opt-in offline routes inherit authentication, bounded reads and admission control.
using EInvoice.Countries.Italy;
using EInvoice.Countries.Spain;
using EInvoice.Countries.Romania;
using EInvoice.Countries.Hungary;
using EInvoice.Erp;

internal static class NationalRoutes
{
    public static void Map(RouteGroupBuilder group, Func<HttpRequest, CancellationToken, Task<(byte[]? Bytes,string? Error)>> read)
    {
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
