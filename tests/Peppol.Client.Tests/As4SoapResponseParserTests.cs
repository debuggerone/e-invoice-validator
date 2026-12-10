// Checks SOAP response structure and rejects DTDs and oversized XML.

using System;
using System.IO;
using System.Text;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4SoapResponseParserTests
{
    private static byte[] Utf8(string xml) => Encoding.UTF8.GetBytes(xml);
    private const string Ns = "http://www.w3.org/2003/05/soap-envelope";

    [Fact]
    public void AcceptsWellFormedSoap12Envelope()
    {
        var doc = As4SoapResponseParser.Parse(Utf8(
            $"<s:Envelope xmlns:s='{Ns}'><s:Header/><s:Body/></s:Envelope>"));
        Assert.Equal("Envelope", doc.DocumentElement!.LocalName);
    }

    [Theory]
    [InlineData("<Envelope><Header/><Body/></Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Body/><s:Header/></s:Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body/><s:Body/></s:Envelope>")]
    [InlineData("<s:Envelope xmlns:s='http://www.w3.org/2003/05/soap-envelope'><s:Header/><s:Body><s:Body/></s:Body></s:Envelope>")]
    public void RejectsInvalidSoapStructure(string xml) =>
        Assert.Throws<InvalidDataException>(() => As4SoapResponseParser.Parse(Utf8(xml)));

    [Fact]
    public void RejectsDtd()
    {
        var xml = $"<!DOCTYPE s:Envelope [<!ENTITY x 'secret'>]><s:Envelope xmlns:s='{Ns}'><s:Header/><s:Body>&x;</s:Body></s:Envelope>";
        Assert.Throws<System.Xml.XmlException>(() => As4SoapResponseParser.Parse(Utf8(xml)));
    }

    [Fact]
    public void RejectsOversizedXml() =>
        Assert.Throws<InvalidDataException>(() =>
            As4SoapResponseParser.Parse(new byte[As4HttpResponseReader.DefaultMaxBytes + 1]));
}
