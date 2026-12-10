// Checks deterministic MIME mutations and rejection of oversized or ambiguous headers.

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class AdversarialMimeTests
{
    [Fact]
    public async Task SeededMimeRoundTripsAndMutationsAreDeterministic()
    {
        var random = new Random(880112);
        var soap = XDocument.Parse("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body/></s:Envelope>");
        // Minimal fixed wire fixture: unlike MultipartContent its boundary is stable.
        const string fixture = "--b\r\nContent-Type: application/soap+xml\r\nContent-ID: <s@example.org>\r\n\r\n<s/>\r\n--b\r\nContent-Type: application/octet-stream\r\nContent-ID: <a@example.org>\r\n\r\nx\r\n--b--\r\n";
        for (var i = 0; i < 128; i++)
        {
            var payload = new byte[1 + random.Next(256)];
            random.NextBytes(payload);
            using var package = As4MimePackage.Create(soap, payload);
            var wire = await package.ReadAsByteArrayAsync();
            var contentType = package.Headers.ContentType!.ToString();
            var parsed = As4MimeReader.Parse(wire, contentType);
            Assert.Equal(payload, parsed.Attachment);
            Assert.Equal("rootpart@peppol", parsed.SoapContentId);
            Assert.Equal("payload@peppol", parsed.AttachmentContentId);
            var mutated = Encoding.ASCII.GetBytes(fixture);
            mutated[random.Next(mutated.Length)] ^= (byte)(1 << random.Next(8));
            try
            {
                var first = As4MimeReader.Parse(mutated, "multipart/related; boundary=b");
                var second = As4MimeReader.Parse(mutated, "multipart/related; boundary=b");
                Assert.Equal(first.Soap, second.Soap);
                Assert.Equal(first.Attachment, second.Attachment);
                Assert.NotEqual(first.SoapContentId, first.AttachmentContentId);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException) { }
        }
    }

    [Fact]
    public void SeededMalformedPackagesCannotBypassSizeOrDuplicateHeaderChecks()
    {
        var random = new Random(880112);
        for (var i = 0; i < 128; i++)
        {
            var payload = new byte[1 + random.Next(256)];
            random.NextBytes(payload);
            Assert.Throws<InvalidDataException>(() => As4MimeReader.Parse(payload, "multipart/related; boundary=b", payload.Length - 1));
            var wire = Encoding.ASCII.GetBytes("--b\r\nContent-Type: application/soap+xml\r\nContent-Type: application/soap+xml\r\nContent-ID: <s>\r\n\r\n<s/>\r\n--b\r\nContent-Type: application/octet-stream\r\nContent-ID: <a>\r\n\r\n" + random.Next().ToString("x") + "\r\n--b--\r\n");
            Assert.Throws<InvalidDataException>(() => As4MimeReader.Parse(wire, "multipart/related; boundary=b"));
        }
    }
}
