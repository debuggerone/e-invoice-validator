// ANAF OAuth REST client. Callers own authorization, refresh and durable upload reconciliation.
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Countries.Romania;
using EInvoice.Erp;

namespace EInvoice.ANAF;

public sealed record FilingOptions(bool Consumer = false, bool ForeignBuyer = false, bool SelfBilling = false, bool Enforcement = false);
public sealed record FilingStatus(string State, string? DownloadId);

public sealed class ANAFClient : IDisposable
{
    private readonly RoFactura invoices;
    private readonly HttpClient http;

    public ANAFClient(string directory, bool production = false, HttpMessageHandler? handler = null)
    {
        invoices = new(directory);
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(production ? "https://api.anaf.ro/prod/FCTEL/rest/" : "https://api.anaf.ro/test/FCTEL/rest/"),
            MaxResponseContentBufferSize = NationalXml.Limit, Timeout = TimeSpan.FromSeconds(60)
        };
    }

    private static string Number(string? value) =>
        value is { Length: > 0 and <= 32 } && value.All(char.IsAsciiDigit) ? value : throw new InvalidDataException("Expected numeric ANAF identifier.");

    private async Task<byte[]> Send(string token, string route, byte[]? body, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        }
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static XElement Header(byte[] response)
    {
        var root = NationalXml.Parse(response).Root!;
        if (root.Name.LocalName != "header" || root.Descendants().Any(n => n.Name.LocalName == "Errors"))
            throw new InvalidDataException("ANAF returned an error or unexpected response.");
        return root;
    }

    public async Task<string> UploadAsync(string token, string cif, byte[] xml, FilingOptions? options = null, CancellationToken ct = default)
    {
        var bytes = (byte[])xml.Clone();
        var standard = RoFactura.Standard(invoices.ReadNative(bytes));
        var route = (options?.Consumer == true ? "uploadb2c" : "upload") + "?standard=" + standard + "&cif=" + Number(cif);
        if (options?.ForeignBuyer == true) route += "&extern=DA";
        if (options?.SelfBilling == true) route += "&autofactura=DA";
        if (options?.Enforcement == true) route += "&executare=DA";
        var header = Header(await Send(token,route,bytes,ct));
        if ((string?)header.Attribute("ExecutionStatus") != "0") throw new InvalidDataException("ANAF upload rejected.");
        return Number((string?)header.Attribute("index_incarcare"));
    }

    public async Task<FilingStatus> StatusAsync(string token, string uploadIndex, CancellationToken ct = default)
    {
        var header = Header(await Send(token,"stareMesaj?id_incarcare=" + Number(uploadIndex),null,ct));
        var state = (string?)header.Attribute("stare");
        return state switch
        {
            "ok" or "nok" => new(state, Number((string?)header.Attribute("id_descarcare"))),
            "in prelucrare" or "XML cu erori nepreluat de sistem" => new(state,null),
            _ => throw new InvalidDataException("Unknown ANAF processing status.")
        };
    }

    public async Task<JsonElement> MessagesAsync(string token, string cif, int days, CancellationToken ct = default)
    {
        if (days is < 1 or > 60) throw new ArgumentOutOfRangeException(nameof(days));
        var bytes = await Send(token,$"listaMesajeFactura?zile={days}&cif={Number(cif)}",null,ct);
        return JsonSerializer.Deserialize<JsonElement>(bytes);
    }

    public async Task<byte[]> DownloadAsync(string token, string id, CancellationToken ct = default)
    {
        var bytes = await Send(token,"descarcare?id=" + Number(id),null,ct);
        using var archive = new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
        if (archive.Entries.Count is 0 or > 32 || archive.Entries.Any(e => e.Length > NationalXml.Limit))
            throw new InvalidDataException("Invalid ANAF archive.");
        return bytes;
    }

    public void Dispose() => http.Dispose();
}
