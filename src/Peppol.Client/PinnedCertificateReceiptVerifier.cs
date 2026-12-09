using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Validates an enveloped XMLDSIG signature on an AS4 SOAP receipt against
/// an explicitly configured, pinned certificate. This is not a complete
/// Peppol receipt or WS-Security interoperability validator.
/// </summary>
public sealed class PinnedCertificateReceiptVerifier : IAs4ReceiptVerifier
{
    private readonly X509Certificate2 _trustedCertificate;
    private readonly As4CertificateTrust _trust;

    public PinnedCertificateReceiptVerifier(X509Certificate2 trustedCertificate, As4CertificateTrust trust)
    {
        ArgumentNullException.ThrowIfNull(trustedCertificate);
        _trustedCertificate = trustedCertificate;
        _trust = trust ?? throw new ArgumentNullException(nameof(trust));
    }

    public Task<As4ReceiptResult> VerifyAsync(ReadOnlyMemory<byte> receipt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new MemoryStream(receipt.ToArray(), writable: false);
        var settings = new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 10_000_000
        };
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var reader = XmlReader.Create(stream, settings))
            document.Load(reader);
        var signatures = document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        if (signatures.Count != 1 || signatures[0] is not XmlElement signature)
            throw new CryptographicException("Exactly one XML signature is required");
        _trust.Validate(_trustedCertificate);
        var signed = new SignedXml(document);
        signed.LoadXml(signature);
        if (signed.SignedInfo?.References.Count != 1)
            throw new CryptographicException("Exactly one signed reference is required");
        var reference = (Reference)signed.SignedInfo.References[0]!;
        if (reference.Uri != "")
            throw new CryptographicException("Only whole-document enveloped signatures are supported");
        if (!signed.CheckSignature(_trustedCertificate, verifySignatureOnly: true))
            throw new CryptographicException("Receipt XML signature verification failed");
        var messageId = document.GetElementsByTagName("RefToMessageId",
            "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/");
        if (messageId.Count != 1 || string.IsNullOrWhiteSpace(messageId[0]?.InnerText))
            throw new CryptographicException("Missing or ambiguous receipt correlation");
        var errors = document.GetElementsByTagName("Error",
            "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/");
        if (errors.Count != 0)
            throw new CryptographicException("AS4 error signal present");
        return Task.FromResult(new As4ReceiptResult(messageId[0]!.InnerText, true, null,
            "Pinned-certificate XMLDSIG verified"));
    }
}
