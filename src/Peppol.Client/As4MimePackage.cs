// Builds MIME packages containing AS4 SOAP and attachment parts.

using System.Net.Http.Headers;
using System.Linq;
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
        if (payload.Length == 0)
            throw new ArgumentException("Payload is empty", nameof(payload));
        if (soapEnvelope.DocumentType is not null)
            throw new ArgumentException("DOCTYPE is not permitted in AS4 SOAP", nameof(soapEnvelope));
        if (soapEnvelope.Root?.Name != XName.Get("Envelope", "http://www.w3.org/2003/05/soap-envelope") ||
            soapEnvelope.Root.Elements(XName.Get("Header", "http://www.w3.org/2003/05/soap-envelope")).Count() != 1 ||
            soapEnvelope.Root.Elements(XName.Get("Body", "http://www.w3.org/2003/05/soap-envelope")).Count() != 1)
            throw new ArgumentException("SOAP 1.2 Envelope with exactly one Header and Body required", nameof(soapEnvelope));
        if (soapEnvelope.Root.Attributes().Any(a => a.IsNamespaceDeclaration &&
            a.Value == "http://schemas.xmlsoap.org/soap/envelope/"))
            throw new ArgumentException("SOAP 1.1 namespace is not permitted", nameof(soapEnvelope));
        XNamespace soap = "http://www.w3.org/2003/05/soap-envelope";
        if (soapEnvelope.Descendants(soap + "Envelope").Count() != 1 ||
            soapEnvelope.Descendants(soap + "Header").Count() != 1 ||
            soapEnvelope.Descendants(soap + "Body").Count() != 1)
            throw new ArgumentException("Nested SOAP envelope structures are not supported", nameof(soapEnvelope));
        var soapChildren = soapEnvelope.Root.Elements().ToArray();
        if (soapChildren.Length != 2 || soapChildren[0].Name != soap + "Header" ||
            soapChildren[1].Name != soap + "Body")
            throw new ArgumentException("SOAP Header must precede SOAP Body", nameof(soapEnvelope));
        var rootId = As4ContentId.Normalize(rootContentId);
        var payloadId = As4ContentId.Normalize(payloadContentId);
        As4ContentId.EnsureUnique(new[] { rootId, payloadId });
        var multipart = new MultipartContent("related");
        multipart.Headers.ContentType!.Parameters.Add(
            new NameValueHeaderValue("type", "\"application/soap+xml\""));
        multipart.Headers.ContentType.Parameters.Add(
            new NameValueHeaderValue("start", "\"<" + rootId + ">\""));
        multipart.Headers.ContentType.Parameters.Add(
            new NameValueHeaderValue("start-info", "\"application/soap+xml\""));
        var soapContent = new ByteArrayContent(Encoding.UTF8.GetBytes(soapEnvelope.ToString(SaveOptions.DisableFormatting)));
        soapContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/soap+xml; charset=utf-8");
        soapContent.Headers.TryAddWithoutValidation("Content-Transfer-Encoding", "binary");
        if (!soapContent.Headers.TryAddWithoutValidation("Content-ID", As4ContentId.ToHeaderValue(rootId)))
            throw new InvalidOperationException("Failed to set SOAP Content-ID");
        multipart.Add(soapContent);
        // The caller may reuse or clear its buffer after this method returns.
        // Freeze the bytes included in the MIME message.
        var attachment = new ByteArrayContent((byte[])payload.Clone());
        attachment.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        attachment.Headers.TryAddWithoutValidation("Content-Transfer-Encoding", "binary");
        if (!attachment.Headers.TryAddWithoutValidation("Content-ID", As4ContentId.ToHeaderValue(payloadId)))
            throw new InvalidOperationException("Failed to set payload Content-ID");
        multipart.Add(attachment);
        return multipart;
    }
}
