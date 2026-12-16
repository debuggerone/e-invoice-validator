// NAV M2M v3: authentication, token exchange, invoice reporting and reconciliation.
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.Countries.Hungary;
using EInvoice.Erp;

namespace EInvoice.NAV;

public sealed class NavCredentials(string login, string taxpayer, string password, string signingKey, string exchangeKey)
{
    internal string Login => login;
    internal string Taxpayer => taxpayer;
    internal string Password => password;
    internal string SigningKey => signingKey;
    internal string ExchangeKey => exchangeKey;
}

public sealed record NavSoftware(string Id, string Name, string Version, string Developer, string Contact, bool Online = false);

public sealed class NAVClient : IDisposable
{
    private static readonly XNamespace Api = "http://schemas.nav.gov.hu/OSA/3.0/api";
    private static readonly XNamespace Common = "http://schemas.nav.gov.hu/NTCA/1.0/common";
    private static readonly XNamespace Data = OnlineSzamla.Namespace;
    private readonly NationalXml apiSchema;
    private readonly OnlineSzamla documents;
    private readonly NavCredentials user;
    private readonly NavSoftware software;
    private readonly HttpClient http;

    public NAVClient(string directory, NavCredentials credentials, NavSoftware software, bool production = false,
        HttpMessageHandler? handler = null)
    {
        apiSchema = new(directory, SchemaPins.common, SchemaPins.invoiceBase, SchemaPins.invoiceApi);
        documents = new(directory);
        user = credentials;
        this.software = software;
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(production ? "https://api.onlineszamla.nav.gov.hu/invoiceService/v3/" :
                "https://api-test.onlineszamla.nav.gov.hu/invoiceService/v3/"),
            MaxResponseContentBufferSize = NationalXml.Limit, Timeout = TimeSpan.FromSeconds(60)
        };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
    }

    private static string Hash(string value) => Convert.ToHexString(SHA3_512.HashData(Encoding.UTF8.GetBytes(value)));
    private static XElement A(string key, params object?[] values) => new(Api + key,values);
    private static XElement C(string key, params object?[] values) => new(Common + key,values);

    private async Task<XElement> Request(string method, string indexHash, CancellationToken ct, params XElement[] payload)
    {
        var requestId = Convert.ToHexString(RandomNumberGenerator.GetBytes(14));
        var utc = DateTime.UtcNow;
        var signature = Hash(requestId + utc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + user.SigningKey + indexHash);
        var envelope = new XDocument(A(method + "Request",new XAttribute(XNamespace.Xmlns + "common",Common.NamespaceName),
            C("header",C("requestId",requestId),C("timestamp",utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture)),
                C("requestVersion","3.0"),C("headerVersion","1.0")),
            C("user",C("login",user.Login),C("passwordHash",new XAttribute("cryptoType","SHA-512"),
                Convert.ToHexString(SHA512.HashData(Encoding.UTF8.GetBytes(user.Password)))),C("taxNumber",user.Taxpayer),
                C("requestSignature",new XAttribute("cryptoType","SHA3-512"),signature)),
            A("software",A("softwareId",software.Id),A("softwareName",software.Name),
                A("softwareOperation",software.Online ? "ONLINE_SERVICE" : "LOCAL_SOFTWARE"),
                A("softwareMainVersion",software.Version),A("softwareDevName",software.Developer),A("softwareDevContact",software.Contact)),
            payload));
        apiSchema.Validate(envelope);
        using var content = new ByteArrayContent(NationalXml.Serialize(envelope));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/xml") { CharSet = "utf-8" };
        using var response = await http.PostAsync(char.ToLowerInvariant(method[0]) + method[1..],content,ct);
        response.EnsureSuccessStatusCode();
        var result = NationalXml.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        apiSchema.Validate(result);
        var root = result.Root!;
        if (root.Name != Api + (method + "Response") || (string?)root.Element(Common + "header")?.Element(Common + "requestId") != requestId ||
            (string?)root.Element(Common + "result")?.Element(Common + "funcCode") != "OK")
            throw new InvalidDataException("NAV rejected the request or returned an unrelated response.");
        return root;
    }

    private async Task<string> Token(CancellationToken ct)
    {
        var reply = await Request("TokenExchange","",ct);
        var now = DateTimeOffset.UtcNow;
        if ((DateTimeOffset)reply.Element(Api + "tokenValidityFrom")! > now || (DateTimeOffset)reply.Element(Api + "tokenValidityTo")! <= now)
            throw new InvalidDataException("NAV token is outside its validity interval.");
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(user.ExchangeKey);
        if (aes.KeySize != 128) throw new ArgumentException("NAV requires a 16-byte exchange key.");
        var plain = aes.DecryptEcb(Convert.FromBase64String(reply.Element(Api + "encodedExchangeToken")!.Value),PaddingMode.PKCS7);
        try { return new UTF8Encoding(false,true).GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public async Task<string> SubmitAsync(byte[] report, string operation = "CREATE", CancellationToken ct = default)
    {
        var snapshot = (byte[])report.Clone();
        var doc = documents.ReadNative(snapshot);
        var correction = doc.Descendants(Data + "invoiceReference").Any();
        if (operation is not ("CREATE" or "MODIFY" or "STORNO") || correction != (operation != "CREATE"))
            throw new InvalidDataException("NAV operation does not match the document reference.");
        var encoded = Convert.ToBase64String(snapshot);
        var invoice = A("invoiceOperation",A("index",1),A("invoiceOperation",operation),A("invoiceData",encoded));
        if ((bool)doc.Root!.Element(Data + "completenessIndicator")!)
            invoice.Add(A("electronicInvoiceHash",new XAttribute("cryptoType","SHA3-512"),Hash(encoded)));
        var result = await Request("ManageInvoice",Hash(operation + encoded),ct,A("exchangeToken",await Token(ct)),
            A("invoiceOperations",A("compressedContent",false),invoice));
        return result.Element(Api + "transactionId")!.Value;
    }

    public Task<XElement> StatusAsync(string transactionId, CancellationToken ct = default) =>
        Request("QueryTransactionStatus","",ct,A("transactionId",transactionId),A("returnOriginalRequest",false));

    public async Task<byte[]?> DownloadAsync(string number, string? incomingSupplier = null, CancellationToken ct = default)
    {
        var response = await Request("QueryInvoiceData","",ct,A("invoiceNumberQuery",A("invoiceNumber",number),
            A("invoiceDirection",incomingSupplier == null ? "OUTBOUND" : "INBOUND"),
            incomingSupplier == null ? null : A("supplierTaxNumber",incomingSupplier)));
        if (response.Element(Api + "invoiceDataResult") is not { } result) return null;
        var bytes = Convert.FromBase64String(result.Element(Api + "invoiceData")!.Value);
        if ((bool)result.Element(Api + "compressedContentIndicator")!)
        {
            using var stream = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer,ct)) != 0)
            {
                if (output.Length + count > NationalXml.Limit) throw new InvalidDataException("Oversized NAV report.");
                output.Write(buffer,0,count);
            }
            bytes = output.ToArray();
        }
        var doc = documents.ReadNative(bytes);
        if ((string?)doc.Root!.Element(Data + "invoiceNumber") != number) throw new InvalidDataException("Unrelated NAV report.");
        return bytes;
    }

    public void Dispose() => http.Dispose();
}
