// Checks MIME root selection, transfer decoding and standalone SOAP faults.

using System.Text;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4MimeInteroperabilityTests
{
    [Fact]
    public void StartSelectsSoapAfterThePayloadAndDecodesTransferEncodings()
    {
        const string wire = "preamble\r\n--b\r\nContent-Type: application/octet-stream\r\nContent-ID: <file@example.org>\r\nContent-Transfer-Encoding: base64\r\n\r\nAAEC\r\n--b\r\nContent-Type: application/soap+xml;\r\n charset=utf-8\r\nContent-ID: <soap@example.org>\r\n\r\n<Envelope/>\r\n--b--\r\nepilogue";
        var parts = As4MimeReader.Parse(Encoding.ASCII.GetBytes(wire), "multipart/related; boundary=b; start=\"<soap@example.org>\"");
        Assert.Equal("soap@example.org", parts.SoapContentId);
        Assert.Equal("<Envelope/>", Encoding.ASCII.GetString(parts.Soap));
        Assert.Equal(new byte[] { 0, 1, 2 }, parts.Attachment);
    }

    [Fact]
    public void FirstSoapPartMayOmitContentIdWhenStartIsAbsent()
    {
        const string wire = "--b\r\nContent-Type: application/soap+xml\r\n\r\n<Envelope/>\r\n--b\r\nContent-Type: application/octet-stream\r\nContent-ID: <file@example.org>\r\n\r\ndata\r\n--b--\r\n";
        var parts = As4MimeReader.Parse(Encoding.ASCII.GetBytes(wire), "multipart/related; boundary=b; type=\"application/soap+xml\"");
        Assert.Equal("", parts.SoapContentId);
        Assert.Equal("file@example.org", parts.AttachmentContentId);
    }

    [Fact]
    public void StandaloneSoapFaultMayOmitHeader()
    {
        var document = As4SoapResponseParser.Parse(Encoding.UTF8.GetBytes(
            "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body><s:Fault><s:Code><s:Value>s:Receiver</s:Value></s:Code><s:Reason><s:Text xml:lang=\"en\">Unavailable</s:Text></s:Reason></s:Fault></s:Body></s:Envelope>"));
        Assert.Equal("Envelope", document.DocumentElement!.LocalName);
    }
}
