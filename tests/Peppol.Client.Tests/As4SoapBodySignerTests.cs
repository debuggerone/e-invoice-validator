using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4SoapBodySignerTests
{
    [Fact]
    public void SignsSoapBodyAndRejectsUnsignedInput()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml("<soap:Envelope xmlns:soap='http://www.w3.org/2003/05/soap-envelope'><soap:Header/><soap:Body><Test>value</Test></soap:Body></soap:Envelope>");
        var signed = As4SoapBodySigner.Sign(xml, certificate);
        Assert.Single(signed.GetElementsByTagName("Signature",
            "http://www.w3.org/2000/09/xmldsig#").Cast<XmlNode>());
        Assert.Throws<CryptographicException>(() => As4SoapBodySigner.Sign(signed, certificate));
    }

    [Fact]
    public void RequiresSoapHeader()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var xml = new XmlDocument();
        xml.LoadXml("<soap:Envelope xmlns:soap='http://www.w3.org/2003/05/soap-envelope'><soap:Body/></soap:Envelope>");
        Assert.Throws<CryptographicException>(() => As4SoapBodySigner.Sign(xml, certificate));
    }
}
