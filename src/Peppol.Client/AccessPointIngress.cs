// Defines inbound AS4 acceptance, receipt creation, and routing contracts.

using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Constructs a signed AS4 receipt for an authenticated and persisted package.
/// Implementations must calculate and sign the profile-required message-part
/// digests and include the correct sender, recipient and message correlation.
/// </summary>
public interface IAs4ReceiptFactory
{
    Task<byte[]> CreateAsync(ReadOnlyMemory<byte> authenticatedPackage, string contentType, Message message, CancellationToken cancellationToken);
}

public sealed record AcceptedAs4Message(Message Message, byte[] Receipt)
{
    public EInvoice.Validation.Result? BillingValidation
    {
        get; init;
    }
    public EInvoice.Validation.Result? ResponseValidation
    {
        get; init;
    }
    public EInvoice.Validation.Result? ReportingValidation
    {
        get; init;
    }
    public string? PeerAccessPointId
    {
        get; init;
    }
}

/// <summary>
/// Inbound orchestration boundary: authenticate, persist, then create a signed
/// receipt. It is not an HTTP server or a substitute for an AS4 verifier, secure
/// receipt factory, durable transactional inbox or replay policy.
/// </summary>
public sealed class AccessPointIngress
{
    private readonly IncomingMessageReceiver _receiver;
    private readonly IAs4ReceiptFactory _receipts;
    private readonly int _maxPackageBytes;
    private readonly int _maxReceiptBytes;
    private readonly InboundReceiptEvidenceStore _receiptEvidence;

    public AccessPointIngress(IncomingMessageReceiver receiver, IAs4ReceiptFactory receipts,
        int maxPackageBytes = 32 * 1024 * 1024, int maxReceiptBytes = 4 * 1024 * 1024,
        InboundReceiptEvidenceStore? receiptEvidence = null)
    {
        _receiver = receiver ?? throw new ArgumentNullException(nameof(receiver));
        _receipts = receipts ?? throw new ArgumentNullException(nameof(receipts));
        _receiptEvidence = receiptEvidence ?? throw new ArgumentNullException(nameof(receiptEvidence), "Durable inbound receipt evidence is required.");
        if (maxPackageBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxPackageBytes));
        if (maxReceiptBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxReceiptBytes));
        _maxPackageBytes = maxPackageBytes;
        _maxReceiptBytes = maxReceiptBytes;
    }

    public async Task<AcceptedAs4Message> HandleAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken ct = default)
    {
        if (package.IsEmpty || package.Length > _maxPackageBytes)
            throw new ArgumentException("Invalid AS4 package size.", nameof(package));
        // Both verification and receipt generation use identical immutable bytes.
        var copy = package.ToArray();
        var verified = await _receiver.ReceiveWithDiagnosticsAsync(copy, contentType, ct).ConfigureAwait(false);
        var message = verified.Message;
        var receipt = await _receiptEvidence.GetOrCreateAsync(message.Id, copy,
            token => _receipts.CreateAsync(copy, contentType, message, token), ct, verified.ReceiptBinding).ConfigureAwait(false);
        if (receipt is null || receipt.Length == 0 || receipt.Length > _maxReceiptBytes)
            throw new InvalidDataException("Invalid AS4 receipt generated.");
        return new AcceptedAs4Message(message, receipt) { BillingValidation = verified.BillingValidation, ResponseValidation = verified.ResponseValidation, ReportingValidation = verified.ReportingValidation, PeerAccessPointId = verified.PeerAccessPointId };
    }
}
