// Decrypt the outgoing envelope on an in-memory peer and check status and receipt routing.
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using EInvoice.Countries.Poland;
using EInvoice.KSeF;

internal sealed class Simulation(byte[] xml) : HttpMessageHandler
{
    private readonly RSA rsa = RSA.Create(2048);
    private readonly Aes aes = Aes.Create();
    private bool sent;

    public static async Task Exercise(Fa3 fa, byte[] xml, string nip)
    {
        using var client = new KsefClient(fa, KsefEnvironment.Test, new Simulation(xml));
        string access = await client.AuthenticateAsync(nip, "synthetic");
        var submitted = await client.SubmitAsync(access, xml);
        if (!submitted.Closed || (await client.StatusAsync(access, submitted.Session, submitted.Invoice)).GetProperty("status").GetProperty("code").GetInt32() != 200)
            throw new Exception("Status mismatch");
        if (!(await client.DownloadAsync(access, "TEST-1")).SequenceEqual(xml) ||
            !(await client.UpoAsync(access, "S", "I")).SequenceEqual("<UPO/>"u8.ToArray()))
            throw new Exception("Document mismatch");
        await client.InboxAsync(access, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow);
        Console.WriteLine("Passed simulated challenge, token, encrypted submission, status, inbox, download and UPO");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.Host != "api-test.ksef.mf.gov.pl") throw new Exception("Unexpected host");
        var path = request.RequestUri.AbsolutePath[4..];
        if ((path.StartsWith("sessions/") || path.StartsWith("invoices/")) && request.Headers.Authorization?.Parameter != "access")
            throw new Exception("Missing bearer");
        var input = request.Content == null ? default : JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsByteArrayAsync(ct));
        byte[] Decrypt(JsonElement data) => rsa.Decrypt(data.GetBytesFromBase64(), RSAEncryptionPadding.OaepSHA256);
        static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(
            data is byte[] bytes ? bytes : JsonSerializer.SerializeToUtf8Bytes(data)) };
        switch (path)
        {
            case "auth/challenge": return Reply(new { challenge = "test", timestampMs = 123 });
            case "security/public-key-certificates":
                using (var certificate = new CertificateRequest("CN=TEST", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                    .CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1)))
                    return Reply(new[] { new { certificate = certificate.RawData, usage = new[] { "KsefTokenEncryption", "SymmetricKeyEncryption" },
                        validFrom = DateTimeOffset.UtcNow.AddHours(-1), validTo = DateTimeOffset.UtcNow.AddHours(1), publicKeyId = "test" } });
            case "auth/ksef-token":
                if (Encoding.UTF8.GetString(Decrypt(input.GetProperty("encryptedToken"))) != "synthetic|123") throw new Exception("Wrong token");
                return Reply(new { authenticationToken = new { token = "auth" }, referenceNumber = "A" });
            case "auth/rev2/A": case "sessions/S/invoices/I": return Reply(new { status = new { code = 200 } });
            case "auth/token/redeem": return Reply(new { accessToken = new { token = "access" } });
            case "sessions/online":
                var encryption = input.GetProperty("encryption");
                aes.Key = Decrypt(encryption.GetProperty("encryptedSymmetricKey"));
                aes.IV = encryption.GetProperty("initializationVector").GetBytesFromBase64();
                return Reply(new { referenceNumber = "S" });
            case "sessions/online/S/invoices":
                var bytes = input.GetProperty("encryptedInvoiceContent").GetBytesFromBase64();
                if (!aes.DecryptCbc(bytes, aes.IV).SequenceEqual(xml) ||
                    !input.GetProperty("encryptedInvoiceHash").GetBytesFromBase64().SequenceEqual(SHA256.HashData(bytes)) ||
                    !input.GetProperty("invoiceHash").GetBytesFromBase64().SequenceEqual(SHA256.HashData(xml)))
                    throw new Exception("Incorrect envelope");
                sent = true;
                return Reply(new { referenceNumber = "I" });
            case "sessions/online/S/close" when sent: return Reply(new { });
            case "invoices/query/metadata": return Reply(new { hasMore = false });
            case "invoices/ksef/TEST-1": return Reply(xml);
            case "sessions/S/invoices/I/upo": return Reply("<UPO/>"u8.ToArray());
            default: throw new Exception(path);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { aes.Dispose(); rsa.Dispose(); }
        base.Dispose(disposing);
    }
}
