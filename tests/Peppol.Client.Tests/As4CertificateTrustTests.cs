// Checks acceptance of a pinned certificate and rejection of a wrong pin.

using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4CertificateTrustTests
{
    [Fact]
    public void TrustedPinnedSelfSignedCertificateIsAccepted()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        byte[] pin = SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo());
        var roots = new X509Certificate2Collection { cert };
        var trust = new As4CertificateTrust(pin, roots, X509RevocationMode.NoCheck);
        trust.Validate(cert);
    }

    [Fact]
    public void WrongPinIsRejected()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=AS4 test", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var trust = new As4CertificateTrust(new byte[32],
            new X509Certificate2Collection { cert }, X509RevocationMode.NoCheck);
        Assert.Throws<CryptographicException>(() => trust.Validate(cert));
    }
}
