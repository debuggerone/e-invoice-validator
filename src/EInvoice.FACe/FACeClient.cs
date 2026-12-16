// FacturaSSPP2 RPC/literal client. Signing keys remain with the operator's WS-Security provider.
using System.Net.Http.Headers;
using System.Xml.Linq;
using EInvoice.Countries.Spain;
using EInvoice.Erp;

namespace EInvoice.FACe;

public sealed record FACeResult(string Code, string Description, string? Registration, string? ProcessingCode, string? CancellationCode);

public sealed class FACeClient : IDisposable
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Service = "https://webservice.face.gob.es";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";
    private readonly Facturae schema;
    private readonly HttpClient http;
    private readonly Func<byte[],CancellationToken,Task<byte[]>> secure;

    public FACeClient(string directory, Uri endpoint, Func<byte[],CancellationToken,Task<byte[]>> signEnvelope,
        HttpMessageHandler? handler = null)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != "https" || endpoint.UserInfo != "" || endpoint.Fragment != "")
            throw new ArgumentException("Supply the registered FACe HTTPS endpoint.");
        schema = new(directory);
        secure = signEnvelope ?? throw new ArgumentNullException(nameof(signEnvelope));
        http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { BaseAddress = endpoint, Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = NationalXml.Limit };
    }

    public Task<FACeResult> SubmitAsync(string email, string fileName, byte[] signedXml, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(['/', '\\']) >= 0 ||
            !(fileName.EndsWith(".xsig",StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Supply an XML or XSIG filename.");
        var snapshot = (byte[])signedXml.Clone();
        var document = schema.ReadNative(snapshot).Root!;
        if (document.Element(Ds + "Signature") == null) throw new InvalidDataException("Signed Facturae required.");
        var offices = document.Element("Parties")!.Element("BuyerParty")!.Element("AdministrativeCentres");
        foreach (var role in new[] { "01", "02", "03" })
            if (offices?.Elements("AdministrativeCentre").Count(o => (string?)o.Element("RoleTypeCode") == role &&
                    !string.IsNullOrWhiteSpace((string?)o.Element("CentreCode"))) != 1)
                throw new InvalidDataException("Supply each required DIR3 role once.");
        return Call("enviarFactura",new XElement("request",new XElement("correo",email),
            new XElement("factura",new XElement("factura",Convert.ToBase64String(snapshot)),new XElement("nombre",fileName),
                new XElement("mime","application/xml")),new XElement("anexos")),null,ct);
    }

    public Task<FACeResult> StatusAsync(string registration, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(registration);
        return Call("consultarFactura",new XElement("numeroRegistro",registration),registration,ct);
    }

    private async Task<FACeResult> Call(string method, XElement parameter, string? expected, CancellationToken ct)
    {
        var envelope = new XDocument(new XElement(Soap + "Envelope",new XAttribute(XNamespace.Xmlns + "s",Soap.NamespaceName),
            new XElement(Soap + "Header"),new XElement(Soap + "Body",new XElement(Service + method,parameter))));
        var signed = await secure(NationalXml.Serialize(envelope),ct);
        var secured = NationalXml.Parse(signed).Element(Soap + "Envelope");
        if (secured?.Element(Soap + "Header")?.Descendants(Ds + "Signature").Any() != true ||
            secured.Element(Soap + "Body")?.Element(Service + method) == null)
            throw new InvalidDataException("Missing signed FACe SOAP envelope.");
        using var request = new HttpRequestMessage(HttpMethod.Post,http.BaseAddress);
        request.Headers.Add("SOAPAction",$"\"{Service}#{method}\"");
        request.Content = new ByteArrayContent(signed);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("text/xml") { CharSet = "utf-8" };
        using var response = await http.SendAsync(request,ct);
        response.EnsureSuccessStatusCode();
        var message = NationalXml.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var wrapper = message.Element(Soap + "Envelope")?.Elements(Soap + "Body").SingleOrDefault()?.Elements().SingleOrDefault();
        if (wrapper?.Name != Service + (method + "Response")) throw new InvalidDataException("Unexpected FACe result.");
        var result = wrapper.Element("return") ?? throw new InvalidDataException("Missing FACe response.");
        var outcome = result.Element("resultado");
        var code = (string?)outcome?.Element("codigo") ?? throw new InvalidDataException("Missing FACe status.");
        var invoice = result.Element("factura");
        var registration = (string?)invoice?.Element("numeroRegistro");
        if (expected != null && registration != null && registration != expected) throw new InvalidDataException("Unrelated FACe registration.");
        return new(code,(string?)outcome?.Element("descripcion") ?? "",registration,
            (string?)invoice?.Element("tramitacion")?.Element("codigo"),(string?)invoice?.Element("anulacion")?.Element("codigo"));
    }

    public void Dispose() => http.Dispose();
}
