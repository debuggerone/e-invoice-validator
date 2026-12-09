using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;

namespace Peppol.Client;

/// <summary>Constructs an AS4-style SOAP + payload MIME package.
/// Full Peppol AS4 conformance requires WS-Security, signed MIME parts,
/// profile headers and independent interoperability testing.</summary>
public static class As4MimePackage
{
    public static MultipartContent Create(XDocument soapEnvelope, byte[] payload) =>
        Create(soapEnvelope, payload, "rootpart@peppol", "payload@peppol");

    public static MultipartContent Create(XDocument soapEnvelope, byte[] payload,
        string rootContentId, string payloadContentId)
    {
        ArgumentNullException.ThrowIfNull(soapEnvelope);
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length == 0) throw new ArgumentException("Payload is empty", nameof(payload));
        var rootId = As4ContentId.Normalize(rootContentId);
        var payloadId = As4ContentId.Normalize(payloadContentId);
        As4ContentId.EnsureUnique(new[] { rootId, payloadId });
        var multipart = new MultipartContent("related");
        multipart.Headers.ContentType!.Parameters.Add(
            new NameValueHeaderValue("type", "\\\"application/soap+xml\\\""));
        multipart.Headers.ContentType.Parameters.Add(
            new NameValueHeaderValue("start", "\\\"<" + rootId + ">\\\""));
        var soap = new ByteArrayContent(Encoding.UTF8.GetBytes(soapEnvelope.ToString(SaveOptions.DisableFormatting)));
        soap.Headers.ContentType = MediaTypeHeaderValue.Parse("application/soap+xml; charset=utf-8");
        soap.Headers.TryAddWithoutValidation("Content-ID", As4ContentId.ToHeaderValue(rootId));
        multipart.Add(soap);
        var attachment = new ByteArrayContent(payload);
        attachment.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        attachment.Headers.TryAddWithoutValidation("Content-ID", As4ContentId.ToHeaderValue(payloadId));
        multipart.Add(attachment);
        return multipart;
    }
}
