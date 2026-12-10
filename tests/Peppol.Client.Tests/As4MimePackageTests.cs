// Checks multipart construction and rejection of ambiguous or malformed SOAP packages.

using System;
using System.Linq;
using System.Xml.Linq;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4MimePackageTests
{
    private static XDocument Envelope() => XDocument.Parse(
        "<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body/></s:Envelope>");

    [Fact]
    public void CreatesMultipartWithAddressableRootAndPayload()
    {
        using var multipart = As4MimePackage.Create(Envelope(), new byte[] { 1, 2 },
            "soap@example.org", "invoice@example.org");
        Assert.Equal("multipart/related", multipart.Headers.ContentType!.MediaType);
        Assert.Contains(multipart.Headers.ContentType.Parameters,
            p => p.Name == "start" && p.Value!.Contains("soap@example.org"));
        Assert.Contains(multipart.Headers.ContentType.Parameters,
            p => p.Name == "type" && p.Value!.Contains("application/soap+xml"));
        Assert.Contains(multipart.Headers.ContentType.Parameters,
            p => p.Name == "start-info" && p.Value!.Contains("application/soap+xml"));
        Assert.All(multipart, part => Assert.Equal("binary",
            part.Headers.GetValues("Content-Transfer-Encoding").Single()));
        Assert.Equal("<soap@example.org>", multipart.First().Headers.GetValues("Content-ID").Single());
        Assert.Equal("<invoice@example.org>", multipart.Skip(1).Single().Headers.GetValues("Content-ID").Single());
    }

    [Theory]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body><s:Body/></s:Body></s:Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header><s:Header/></s:Header><s:Body/></s:Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Body/><s:Header/></s:Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body/><Extra/></s:Envelope>")]
    public void RejectsAmbiguousOrOutOfOrderSoapStructure(string xml) =>
        Assert.Throws<ArgumentException>(() =>
            As4MimePackage.Create(XDocument.Parse(xml), new byte[] { 1 }));

    [Fact]
    public async Task SnapshotsAttachmentBytes()
    {
        var bytes = new byte[] { 1, 2, 3 };
        using var multipart = As4MimePackage.Create(Envelope(), bytes);
        bytes[0] = 99;
        Assert.Equal(new byte[] { 1, 2, 3 },
            await multipart.Skip(1).Single().ReadAsByteArrayAsync());
    }

    [Fact]
    public void RejectsDoctype()
    {
        var document = XDocument.Parse(
            "<!DOCTYPE s:Envelope [<!ENTITY x 'test'>]>" +
            "<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body/></s:Envelope>");
        Assert.Throws<ArgumentException>(() =>
            As4MimePackage.Create(document, new byte[] { 1 }));
    }

    [Fact]
    public void RejectsMixedSoapNamespaceDeclarations()
    {
        var document = XDocument.Parse(
            "<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope' " +
            "xmlns:old='http://schemas.xmlsoap.org/soap/envelope/'><s:Header/><s:Body/></s:Envelope>");
        Assert.Throws<ArgumentException>(() =>
            As4MimePackage.Create(document, new byte[] { 1 }));
    }

    [Fact]
    public void RejectsDuplicateContentIds() =>
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4MimePackage.Create(Envelope(), new byte[] { 1 }, "same@example.org", "<same@example.org>"));

    [Fact]
    public void RejectsNonSoapEnvelope() =>
        Assert.Throws<ArgumentException>(() =>
            As4MimePackage.Create(XDocument.Parse("<Envelope/>"), new byte[] { 1 }));

    [Fact]
    public void RejectsEmptyPayload() =>
        Assert.Throws<ArgumentException>(() =>
            As4MimePackage.Create(Envelope(), Array.Empty<byte>()));
}
