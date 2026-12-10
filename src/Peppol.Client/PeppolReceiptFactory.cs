// Creates receipts for accepted Peppol AS4 messages.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Builds an NRR receipt for the supported AS4 profile subset. It independently
/// re-verifies the package before copying the original signed-part references.
/// The hosting ingress must persist the verified message before calling this.
/// </summary>
public sealed class PeppolReceiptFactory : IAs4ReceiptFactory
{
    private readonly X509Certificate2 _recipientCertificate;
    private readonly X509Certificate2 _receiptSigningCertificate;
    private readonly As4SignedMessageVerifier _signature;
    private readonly Func<DateTimeOffset> _clock;

    public PeppolReceiptFactory(X509Certificate2 recipientCertificate, X509Certificate2 receiptSigningCertificate,
        As4SignedMessageVerifier signature, Func<DateTimeOffset>? clock = null)
    {
        _recipientCertificate = recipientCertificate ?? throw new ArgumentNullException(nameof(recipientCertificate));
        _receiptSigningCertificate = receiptSigningCertificate ?? throw new ArgumentNullException(nameof(receiptSigningCertificate));
        _signature = signature ?? throw new ArgumentNullException(nameof(signature));
        if (!string.Equals(PeppolCertificateIdentity.AccessPointSubjectCommonName(recipientCertificate), signature.ReceiverAccessPointId, StringComparison.Ordinal) ||
            !string.Equals(PeppolCertificateIdentity.AccessPointSubjectCommonName(receiptSigningCertificate), signature.ReceiverAccessPointId, StringComparison.Ordinal))
            throw new ArgumentException("Recipient and receipt signing certificates must match the configured access point identity.");
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public Task<byte[]> CreateAsync(ReadOnlyMemory<byte> authenticatedPackage, string contentType, Message message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        var parts = As4MimeReader.Parse(authenticatedPackage, contentType);
        var compressed = As4EncryptedAttachmentReader.Decrypt(parts, _recipientCertificate);
        try
        {
            var envelope = _signature.Verify(parts, compressed);
            var ns = new XmlNamespaceManager(envelope.NameTable);
            ns.AddNamespace("s", "http://www.w3.org/2003/05/soap-envelope");
            ns.AddNamespace("eb", "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/");
            var ids = envelope.SelectNodes("/s:Envelope/s:Header/eb:Messaging/eb:UserMessage/eb:MessageInfo/eb:MessageId", ns);
            if (ids?.Count != 1 || !string.Equals(ids[0]?.InnerText, message.Id, StringComparison.Ordinal))
                throw new CryptographicException("Receipt message ID does not match the authenticated package.");
            var references = As4SignedPartReferences.Extract(envelope);
            var signalId = Guid.NewGuid().ToString("N") + "@peppol.local";
            return Task.FromResult(As4NonRepudiationReceipt.Create(signalId, message.Id, _clock(), _receiptSigningCertificate, references));
        }
        finally { CryptographicOperations.ZeroMemory(compressed); }
    }
}
