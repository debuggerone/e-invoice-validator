// KSeF API v2 transport. Environments are fixed so callers cannot redirect credentials to arbitrary hosts.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EInvoice.Countries.Poland;

namespace EInvoice.KSeF;

public enum KsefEnvironment { Test, Demo, Production }
public sealed record Submission(string Session, string Invoice, string Sha256, bool Closed);
public sealed class KsefException(HttpStatusCode code, TimeSpan? retryAfter)
    : HttpRequestException($"KSeF returned HTTP {(int)code}.", null, code)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class KsefClient : IDisposable
{
    private readonly HttpClient http;
    private readonly Fa3 schema;
    private readonly Uri endpoint;

    public KsefClient(Fa3 schema, KsefEnvironment environment = KsefEnvironment.Test,
        HttpMessageHandler? handler = null)
    {
        this.schema = schema;
        endpoint = new Uri(environment switch
        {
            KsefEnvironment.Test => "https://api-test.ksef.mf.gov.pl/v2/",
            KsefEnvironment.Demo => "https://api-demo.ksef.mf.gov.pl/v2/",
            KsefEnvironment.Production => "https://api.ksef.mf.gov.pl/v2/",
            _ => throw new ArgumentOutOfRangeException(nameof(environment))
        });
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    }

    private static string Segment(string value) =>
        value.Length is > 0 and <= 128 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? value : throw new ArgumentException("Invalid KSeF identifier.");

    private async Task<byte[]> Send(HttpMethod method, string path, string? token, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(endpoint, path));
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) request.Content = body is string xml
            ? new StringContent(xml, Encoding.UTF8, "application/xml") : JsonContent.Create(body);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new KsefException(response.StatusCode, response.Headers.RetryAfter?.Delta);
        await response.Content.LoadIntoBufferAsync(Fa3.MaximumBytes, timeout.Token);
        return await response.Content.ReadAsByteArrayAsync(timeout.Token);
    }

    private async Task<JsonElement> Json(HttpMethod method, string path, string? token, object? body, CancellationToken ct) =>
        JsonSerializer.Deserialize<JsonElement>(await Send(method, path, token, body, ct));

    private static string Text(JsonElement data, string key) =>
        data.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing KSeF response field.");

    private async Task<(string Id, string Cipher)> Encrypt(string use, byte[] input, CancellationToken ct)
    {
        var certificates = await Json(HttpMethod.Get, "security/public-key-certificates", null, null, ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var item in certificates.EnumerateArray())
        {
            if (!item.GetProperty("usage").EnumerateArray().Any(x => x.GetString() == use) ||
                item.GetProperty("validFrom").GetDateTimeOffset() > now ||
                item.GetProperty("validTo").GetDateTimeOffset() <= now) continue;
            using var cert = X509CertificateLoader.LoadCertificate(item.GetProperty("certificate").GetBytesFromBase64());
            using var key = cert.GetRSAPublicKey();
            if (key == null || key.KeySize < 2048 || cert.NotBefore.ToUniversalTime() > now.UtcDateTime ||
                cert.NotAfter.ToUniversalTime() <= now.UtcDateTime) continue;
            return (Text(item, "publicKeyId"), Convert.ToBase64String(key.Encrypt(input, RSAEncryptionPadding.OaepSHA256)));
        }
        throw new CryptographicException("No valid Ministry encryption key.");
    }

    public async Task<string> AuthenticateAsync(string nip, string ksefToken, CancellationToken ct = default)
    {
        if (!Fa3.IsNip(nip) || string.IsNullOrWhiteSpace(ksefToken)) throw new ArgumentException("Missing KSeF credentials.");
        var challenge = await Json(HttpMethod.Post, "auth/challenge", null, null, ct);
        var payload = Encoding.UTF8.GetBytes(ksefToken + "|" + challenge.GetProperty("timestampMs").GetRawText());
        try
        {
            var key = await Encrypt("KsefTokenEncryption", payload, ct);
            var auth = await Json(HttpMethod.Post, "auth/ksef-token", null, new
            {
                challenge = Text(challenge, "challenge"), contextIdentifier = new { type = "Nip", value = nip },
                encryptedToken = key.Cipher, publicKeyId = key.Id
            }, ct);
            return await Redeem(auth, ct);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    public async Task<string> AuthenticateWithSignatureAsync(string nip, Func<string, string> sign, CancellationToken ct = default)
    {
        if (!Fa3.IsNip(nip)) throw new ArgumentException("Invalid NIP.");
        var challenge = await Json(HttpMethod.Post, "auth/challenge", null, null, ct);
        XNamespace ns = "http://ksef.mf.gov.pl/auth/token/2.0";
        var request = new XElement(ns + "AuthTokenRequest",
            new XElement(ns + "Challenge", Text(challenge, "challenge")),
            new XElement(ns + "ContextIdentifier", new XElement(ns + "Nip", nip)),
            new XElement(ns + "SubjectIdentifierType", "certificateSubject"));
        return await Redeem(await Json(HttpMethod.Post, "auth/xades-signature", null,
            sign(request.ToString(SaveOptions.DisableFormatting)), ct), ct);
    }

    private async Task<string> Redeem(JsonElement auth, CancellationToken ct)
    {
        var reference = Segment(Text(auth, "referenceNumber"));
        var token = Text(auth.GetProperty("authenticationToken"), "token");
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var result = await Json(HttpMethod.Get, "auth/rev2/" + reference, token, null, ct);
            var status = result.GetProperty("status").GetProperty("code").GetInt32();
            if (status == 200)
            {
                var response = await Json(HttpMethod.Post, "auth/token/redeem", token, null, ct);
                return Text(response.GetProperty("accessToken"), "token");
            }
            if (status != 100) throw new InvalidOperationException($"KSeF authentication status {status}.");
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        throw new TimeoutException("Authentication is still pending.");
    }

    public async Task<Submission> SubmitAsync(string access, byte[] xml, CancellationToken ct = default)
    {
        if (xml.Length > Fa3.MaximumBytes) throw new InvalidDataException("Invoice too large.");
        var invoice = (byte[])xml.Clone();
        var errors = schema.Validate(invoice);
        if (errors.Count != 0) throw new InvalidDataException(errors[0].Code);
        using var aes = Aes.Create();
        aes.KeySize = 256;
        var rawKey = aes.Key;
        (string Id, string Cipher) key;
        try { key = await Encrypt("SymmetricKeyEncryption", rawKey, ct); }
        finally { CryptographicOperations.ZeroMemory(rawKey); }
        var cipher = aes.EncryptCbc(invoice, aes.IV, PaddingMode.PKCS7);
        var hash = Convert.ToBase64String(SHA256.HashData(invoice));
        var open = await Json(HttpMethod.Post, "sessions/online", access, new
        {
            formCode = new { systemCode = "FA (3)", schemaVersion = "1-0E", value = "FA" },
            encryption = new { encryptedSymmetricKey = key.Cipher, initializationVector = aes.IV, publicKeyId = key.Id }
        }, ct);
        var session = Segment(Text(open, "referenceNumber"));
        string reference;
        try
        {
            var sent = await Json(HttpMethod.Post, $"sessions/online/{session}/invoices", access, new
            {
                invoiceHash = hash, invoiceSize = invoice.Length,
                encryptedInvoiceHash = SHA256.HashData(cipher), encryptedInvoiceSize = cipher.Length,
                encryptedInvoiceContent = cipher, offlineMode = false
            }, ct);
            reference = Text(sent, "referenceNumber");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or KeyNotFoundException)
        {
            throw new SubmissionException(session, hash, ex);
        }
        try { await CloseAsync(access, session, ct); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new(session, reference, hash, false);
        }
        return new(session, reference, hash, true);
    }

    public async Task CloseAsync(string access, string session, CancellationToken ct = default) =>
        _ = await Send(HttpMethod.Post, $"sessions/online/{Segment(session)}/close", access, null, ct);

    public Task<JsonElement> StatusAsync(string access, string session, string? invoice = null, CancellationToken ct = default) =>
        Json(HttpMethod.Get, $"sessions/{Segment(session)}" + (invoice == null ? "" : "/invoices/" + Segment(invoice)), access, null, ct);

    public Task<JsonElement> SessionInvoicesAsync(string access, string session, CancellationToken ct = default) =>
        Json(HttpMethod.Get, $"sessions/{Segment(session)}/invoices", access, null, ct);

    public Task<JsonElement> InboxAsync(string access, DateTimeOffset from, DateTimeOffset to, int page = 0, CancellationToken ct = default)
    {
        if (page < 0 || from >= to) throw new ArgumentException("Invalid date range or page.");
        return Json(HttpMethod.Post, $"invoices/query/metadata?pageOffset={page}&pageSize=100&sortOrder=Asc", access,
            new { subjectType = "Subject2", dateRange = new { dateType = "PermanentStorage", from, to } }, ct);
    }

    public async Task<byte[]> DownloadAsync(string access, string number, CancellationToken ct = default)
    {
        var xml = await Send(HttpMethod.Get, "invoices/ksef/" + Segment(number), access, null, ct);
        _ = schema.Read(xml);
        return xml;
    }

    public Task<byte[]> UpoAsync(string access, string session, string invoice, CancellationToken ct = default) =>
        Send(HttpMethod.Get, $"sessions/{Segment(session)}/invoices/{Segment(invoice)}/upo", access, null, ct);

    public void Dispose() => http.Dispose();
}

public sealed class SubmissionException(string session, string hash, Exception cause)
    : Exception("Reconcile the KSeF session before retrying.", cause)
{
    public string Session { get; } = session;
    public string Sha256 { get; } = hash;
}
