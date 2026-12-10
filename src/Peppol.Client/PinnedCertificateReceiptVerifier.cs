// Verifies receipt evidence against a pinned certificate.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>Validates receipt evidence against the exact authenticated outbound message and its parts.</summary>
public interface IAs4ReceiptEvidenceValidator
{
    void Validate(XmlDocument signedReceipt);
}

/// <summary>
/// Validates an enveloped XMLDSIG signature on an AS4 SOAP receipt against
/// an explicitly configured, pinned certificate. This is not a complete
/// Peppol receipt or WS-Security interoperability validator.
/// </summary>
public sealed class PinnedCertificateReceiptVerifier : IAs4ReceiptVerifier
{
    private readonly X509Certificate2 _trustedCertificate;
    private readonly As4CertificateTrust _trust;
    private readonly IAs4ReceiptEvidenceValidator? _evidence;

    public PinnedCertificateReceiptVerifier(X509Certificate2 trustedCertificate, As4CertificateTrust trust)
    {
        _trustedCertificate = trustedCertificate ?? throw new ArgumentNullException(nameof(trustedCertificate));
        _trust = trust ?? throw new ArgumentNullException(nameof(trust));
    }

    public PinnedCertificateReceiptVerifier(X509Certificate2 trustedCertificate, As4CertificateTrust trust,
        IAs4ReceiptEvidenceValidator evidence) : this(trustedCertificate, trust)
    {
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
    }

    public Task<As4ReceiptResult> VerifyAsync(ReadOnlyMemory<byte> receipt,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new MemoryStream(receipt.ToArray(), writable: false);
        var settings = new XmlReaderSettings
        {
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
        if (signed.SignedInfo?.References.Count != 1 ||
            signed.SignedInfo.SignatureMethod != SignedXml.XmlDsigRSASHA256Url ||
            signed.SignedInfo.CanonicalizationMethod is not (SignedXml.XmlDsigC14NTransformUrl or SignedXml.XmlDsigExcC14NTransformUrl))
            throw new CryptographicException("Unsupported receipt signature or reference count");
        var reference = (Reference)signed.SignedInfo.References[0]!;
        if (reference.Uri != "" || reference.DigestMethod != SignedXml.XmlDsigSHA256Url ||
            reference.TransformChain.Count != 1 ||
            reference.TransformChain[0].Algorithm != SignedXml.XmlDsigEnvelopedSignatureTransformUrl)
            throw new CryptographicException("Only SHA-256 whole-document enveloped signatures are supported");
        if (!signed.CheckSignature(_trustedCertificate, verifySignatureOnly: true))
            throw new CryptographicException("Receipt XML signature verification failed");
        var namespaces = new XmlNamespaceManager(document.NameTable);
        namespaces.AddNamespace("s", "http://www.w3.org/2003/05/soap-envelope");
        namespaces.AddNamespace("eb", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/");
        var messageId = document.SelectNodes("/s:Envelope/s:Header/eb:Messaging/eb:SignalMessage/eb:MessageInfo/eb:RefToMessageId", namespaces);
        var receiptNodes = document.SelectNodes("/s:Envelope/s:Header/eb:Messaging/eb:SignalMessage/eb:Receipt", namespaces);
        if (messageId?.Count != 1 || receiptNodes?.Count != 1 ||
            document.GetElementsByTagName("RefToMessageId", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/").Count != 1 ||
            string.IsNullOrWhiteSpace(messageId?[0]?.InnerText))
            throw new CryptographicException("Missing or ambiguous receipt correlation");
        var errors = document.GetElementsByTagName("Error",
            "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/");
        if (errors.Count != 0)
            throw new CryptographicException("AS4 error signal present");
        if (_evidence is null)
            return Task.FromResult(new As4ReceiptResult(messageId![0]!.InnerText, false, null,
                "The receipt signature is valid. Outbound message-part evidence is required to confirm delivery."));
        _evidence.Validate(document);
        return Task.FromResult(new As4ReceiptResult(messageId![0]!.InnerText, true, null,
            "Pinned-certificate XMLDSIG verified"));
    }
}
