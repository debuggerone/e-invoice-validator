// Checks signature verification and rejects tampering and ambiguous security structures.

using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4SoapBodyVerifierTests
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    [Fact]
    public void VerifiesSignedBodyAndRejectsTampering()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pin = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        var trust = new As4CertificateTrust(pin,
            new X509Certificate2Collection(certificate), X509RevocationMode.NoCheck);

        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml($"<s:Envelope xmlns:s='{Soap}'><s:Header/><s:Body><Value>original</Value></s:Body></s:Envelope>");
        var signed = As4SoapBodySigner.Sign(xml, certificate);
        As4SoapBodyVerifier.Verify(signed, certificate, trust);
        var wire = new XmlDocument { PreserveWhitespace = true };
        wire.LoadXml(signed.OuterXml);
        As4SoapBodyVerifier.Verify(wire, certificate, trust);

        var altered = (XmlDocument)signed.CloneNode(true);
        var value = altered.GetElementsByTagName("Value")[0]!;
        value.InnerText = "tampered";
        Assert.Throws<CryptographicException>(() =>
            As4SoapBodyVerifier.Verify(altered, certificate, trust));
    }

    [Fact]
    public void RejectsNestedWsSecurityEvenWithValidBodySignature()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pin = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        var trust = new As4CertificateTrust(pin,
            new X509Certificate2Collection(certificate), X509RevocationMode.NoCheck);

        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml($"<s:Envelope xmlns:s='{Soap}'><s:Header/><s:Body><Value>original</Value></s:Body></s:Envelope>");
        var signed = As4SoapBodySigner.Sign(xml, certificate);
        var header = signed.GetElementsByTagName("Header", Soap)[0]!;
        var nested = signed.CreateElement("wsse", "Security",
            "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd");
        header.AppendChild(nested);
        Assert.Throws<CryptographicException>(() =>
            As4SoapBodyVerifier.Verify(signed, certificate, trust));
    }

    [Fact]
    public void RejectsDuplicateBodyId()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pin = SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());
        var trust = new As4CertificateTrust(pin,
            new X509Certificate2Collection(certificate), X509RevocationMode.NoCheck);

        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml($"<s:Envelope xmlns:s='{Soap}'><s:Header/><s:Body><Value>original</Value></s:Body></s:Envelope>");
        var signed = As4SoapBodySigner.Sign(xml, certificate);
        var body = signed.GetElementsByTagName("Body", Soap)[0]!;
        var duplicate = signed.CreateElement("Duplicate");
        duplicate.SetAttribute("Id", Wsu, "as4-body");
        body.AppendChild(duplicate);
        Assert.Throws<CryptographicException>(() =>
            As4SoapBodyVerifier.Verify(signed, certificate, trust));
    }
}
