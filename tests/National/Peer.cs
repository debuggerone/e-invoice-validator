// Independent in-memory peer for the HTTP envelope, authentication and payload checks.
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.Erp;

internal sealed class Peer(byte[] expected) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var root = NationalXml.Parse(await request.Content!.ReadAsByteArrayAsync(ct)).Root!;
        static HttpResponseMessage Reply(XElement data) => new(HttpStatusCode.OK)
            { Content = new ByteArrayContent(NationalXml.Serialize(new XDocument(data))) };
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace tx = "http://www.fatturapa.gov.it/sdi/ws/trasmissione/v1.0/types";
        if (request.RequestUri!.Host == "sdi.invalid")
        {
            var file = root.Element(soap+"Body")!.Element(tx+"fileSdIAccoglienza")!;
            if (!Convert.FromBase64String(file.Element("File")!.Value).SequenceEqual(expected) ||
                request.Headers.GetValues("SOAPAction").Single() != "\"http://www.fatturapa.it/SdIRiceviFile/RiceviFile\"")
                throw new Exception("SdI wire mismatch");
            return Reply(new XElement(soap+"Envelope",new XElement(soap+"Body",new XElement(tx+"rispostaSdIRiceviFile",
                new XElement("IdentificativoSdI","111"),new XElement("DataOraRicezione","2026-12-10T12:00:00Z")))));
        }
        XNamespace api = "http://schemas.nav.gov.hu/OSA/3.0/api";
        XNamespace common = "http://schemas.nav.gov.hu/NTCA/1.0/common";
        if (request.RequestUri.Host != "api-test.onlineszamla.nav.gov.hu") throw new Exception("Unexpected host");
        var header = root.Element(common+"header")!;
        var time = ((DateTimeOffset)header.Element(common+"timestamp")!).UtcDateTime;
        var signature = header.Element(common+"requestId")!.Value + time.ToString("yyyyMMddHHmmss",CultureInfo.InvariantCulture) + "syntheticKey";
        static string Hash(string v) => Convert.ToHexString(SHA3_512.HashData(Encoding.UTF8.GetBytes(v)));
        var method = request.RequestUri.Segments.Last();
        if (method == "manageInvoice") signature += Hash("CREATE"+Convert.ToBase64String(expected));
        if (root.Descendants(common+"requestSignature").Single().Value != Hash(signature)) throw new Exception("NAV signature mismatch");
        var response = new XElement(api+(root.Name.LocalName[..^7]+"Response"),header,
            new XElement(common+"result",new XElement(common+"funcCode","OK")),root.Element(api+"software"));
        XElement A(string key,params object[] values) => new(api+key,values);
        string Stamp(int minutes) => time.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);
        switch (method)
        {
            case "tokenExchange":
                using (var cipher = Aes.Create())
                {
                    cipher.Key = "1234567890123456"u8.ToArray();
                    response.Add(A("encodedExchangeToken",Convert.ToBase64String(cipher.EncryptEcb("token123"u8,PaddingMode.PKCS7))),
                        A("tokenValidityFrom",Stamp(-1)),A("tokenValidityTo",Stamp(5)));
                }
                break;
            case "manageInvoice":
                if (root.Element(api+"exchangeToken")!.Value != "token123" ||
                    root.Descendants(api+"invoiceData").Single().Value != Convert.ToBase64String(expected)) throw new Exception("NAV payload");
                response.Add(A("transactionId","T123"));
                break;
            case "queryTransactionStatus":
                if (root.Element(api+"transactionId")!.Value != "T123") throw new Exception("NAV transaction");
                break;
            case "queryInvoiceData":
                response.Add(A("invoiceDataResult",A("invoiceData",Convert.ToBase64String(expected)),
                    A("auditData",A("insdate",Stamp(0)),A("insCusUser","tester01"),A("source","XML"),A("originalRequestVersion","3.0")),
                    A("compressedContentIndicator",false)));
                break;
            default: throw new Exception("Unexpected NAV operation");
        }
        return Reply(response);
    }
}
