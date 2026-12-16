// SdICoop RiceviFile SOAP 1.1 and asynchronous delivery notifications.
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using EInvoice.Countries.Italy;
using EInvoice.Erp;

namespace EInvoice.SdI;

public sealed record SdIReceipt(string Identifier, DateTimeOffset Received, string? Error);
public sealed record SdINotification(string Kind, string Identifier, string FileName, IReadOnlyList<string> Errors);

public sealed class SdIClient : IDisposable
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Types = "http://www.fatturapa.gov.it/sdi/ws/trasmissione/v1.0/types";
    private static readonly XNamespace Messages = "http://www.fatturapa.gov.it/sdi/messaggi/v1.0";
    private readonly NationalXml wire;
    private readonly NationalXml notices;
    private readonly FatturaPa invoices;
    private readonly Uri address;
    private readonly HttpClient http;

    public SdIClient(string directory, Uri endpoint, X509Certificate2 certificate, string version = "1.2.3")
        : this(directory, endpoint, Authenticated(certificate), version) { }

    private static HttpClientHandler Authenticated(X509Certificate2 certificate)
    {
        if (!certificate.HasPrivateKey) throw new ArgumentException("Supply an SdICoop client certificate with private key.");
        return new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, ClientCertificates = { certificate } };
    }

    public SdIClient(string directory, Uri endpoint, HttpMessageHandler channel, string version = "1.2.3")
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != "https" || endpoint.UserInfo != "" || endpoint.Fragment != "")
            throw new ArgumentException("Supply the accredited channel HTTPS endpoint.");
        address = endpoint;
        invoices = new(directory, version: version);
        wire = new(directory,SchemaPins.tx);
        notices = new(directory,SchemaPins.dsig,SchemaPins.messages);
        http = new HttpClient(channel) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = NationalXml.Limit };
    }

    public async Task<SdIReceipt> SendAsync(string fileName, byte[] xml, CancellationToken ct = default)
    {
        var bytes = (byte[])xml.Clone();
        var invoice = invoices.ReadNative(bytes);
        var tx = invoice.Root!.Element("FatturaElettronicaHeader")!.Element("DatiTrasmissione")!;
        var sender = tx.Element("IdTrasmittente")!;
        var prefix = sender.Element("IdPaese")!.Value + sender.Element("IdCodice")!.Value + "_";
        if (!fileName.StartsWith(prefix,StringComparison.Ordinal) || !fileName.EndsWith(".xml",StringComparison.Ordinal) ||
            fileName.Length - prefix.Length is < 5 or > 9 || !fileName[prefix.Length..^4].All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException("Invalid SdI transmitter or file sequence.");
        if ((string?)invoice.Root.Attribute("versione") == "FPA12" &&
            invoice.Root.Element(XName.Get("Signature","http://www.w3.org/2000/09/xmldsig#")) == null)
            throw new InvalidDataException("Supply signed FPA12 XML.");
        var payload = new XDocument(new XElement(Types + "fileSdIAccoglienza",
            new XElement("NomeFile",fileName),new XElement("File",Convert.ToBase64String(bytes))));
        wire.Validate(payload);
        var envelope = new XDocument(new XElement(Soap + "Envelope",new XElement(Soap + "Body",payload.Root)));
        using var request = new HttpRequestMessage(HttpMethod.Post,address);
        request.Headers.Add("SOAPAction","\"http://www.fatturapa.it/SdIRiceviFile/RiceviFile\"");
        request.Content = new ByteArrayContent(NationalXml.Serialize(envelope));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
        using var response = await http.SendAsync(request,ct);
        response.EnsureSuccessStatusCode();
        var message = NationalXml.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var result = message.Element(Soap + "Envelope")?.Elements(Soap + "Body").SingleOrDefault()?.Elements().SingleOrDefault();
        if (result?.Name != Types + "rispostaSdIRiceviFile") throw new InvalidDataException("Missing SdI receipt.");
        wire.Validate(new XDocument(result));
        return new(result.Element("IdentificativoSdI")!.Value,(DateTimeOffset)result.Element("DataOraRicezione")!,
            (string?)result.Element("Errore"));
    }

    public SdINotification ReadNotification(byte[] xml, string expectedId, string expectedFile)
    {
        var notice = NationalXml.Parse(xml);
        notices.Validate(notice);
        var root = notice.Root!;
        if (root.Name.Namespace != Messages || (string?)root.Element("IdentificativoSdI") != expectedId ||
            (string?)root.Element("NomeFile") != expectedFile)
            throw new InvalidDataException("Unrelated SdI notification.");
        return new(root.Name.LocalName,expectedId,expectedFile,root.Descendants("Errore")
            .Select(e => (string?)e.Element("Codice") ?? e.Value).ToArray());
    }

    public void Dispose() => http.Dispose();
}
