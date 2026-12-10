// Verifies and processes incoming Peppol messages.

using Peppol.Core;

namespace Peppol.Client;

/// <summary>Authenticates an inbound transport package and returns its verified business message.</summary>
public interface IInboundMessageVerifier
{
    Task<Message> VerifyAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken);
}

public sealed record VerifiedInboundMessage(Message Message, EInvoice.Validation.Result? BillingValidation)
{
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
    public byte[]? ReceiptBinding
    {
        get; init;
    }
}
public interface IInboundMessageVerifierWithDiagnostics : IInboundMessageVerifier
{
    Task<VerifiedInboundMessage> VerifyWithDiagnosticsAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken);
}

/// <summary>Approves the recipient and business capability for a verified message.</summary>
public interface IInboundRoutingPolicy
{
    Task<bool> IsServicedAsync(Participant recipient, Capability capability, CancellationToken cancellationToken);
}

/// <summary>Inbox which atomically rejects conflicting content for an existing authenticated message ID.</summary>
public interface IReplaySafeInbox : IInbox
{
}

/// <summary>
/// Persists an incoming package only after the configured verifier has authenticated it.
/// The verifier owns AS4 signature, encryption, trust, recipient and replay checks. This
/// class does not generate an AS4 receipt; receipt acknowledgement must happen only after
/// successful persistence and under the transport profile's security requirements.
/// </summary>
public sealed class IncomingMessageReceiver
{
    private readonly IInboundMessageVerifier _verifier;
    private readonly IReplaySafeInbox _inbox;
    private readonly IInboundRoutingPolicy _routing;
    private readonly FileInvoiceResponseStore? _responses;
    private readonly FileMessageLevelResponseStore? _messageResponses;
    private readonly int _maxPackageBytes;

    public IncomingMessageReceiver(IInboundMessageVerifier verifier, IReplaySafeInbox inbox, IInboundRoutingPolicy routing,
        int maxPackageBytes = 32 * 1024 * 1024, FileInvoiceResponseStore? responses = null,
        FileMessageLevelResponseStore? messageResponses = null)
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        _routing = routing ?? throw new ArgumentNullException(nameof(routing));
        _responses = responses;
        _messageResponses = messageResponses;
        if (maxPackageBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxPackageBytes));
        _maxPackageBytes = maxPackageBytes;
    }

    public async Task<Message> ReceiveAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken ct = default)
        => (await ReceiveWithDiagnosticsAsync(package, contentType, ct).ConfigureAwait(false)).Message;

    public async Task<VerifiedInboundMessage> ReceiveWithDiagnosticsAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken ct = default)
    {
        if (package.IsEmpty || package.Length > _maxPackageBytes)
            throw new ArgumentException("Invalid inbound package size.", nameof(package));
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ct.ThrowIfCancellationRequested();
        // Isolate validation from mutation of a caller-owned buffer while awaiting.
        var copy = package.ToArray();
        var verified = _verifier is IInboundMessageVerifierWithDiagnostics detailed
            ? await detailed.VerifyWithDiagnosticsAsync(copy, contentType, ct).ConfigureAwait(false)
            : new VerifiedInboundMessage(await _verifier.VerifyAsync(copy, contentType, ct).ConfigureAwait(false), null);
        var message = verified.Message;
        if (message is null || string.IsNullOrWhiteSpace(message.Id) || message.Id.Length > 1024 || message.Id.Any(char.IsControl) ||
            message.Payload is null || message.Payload.Length == 0)
            throw new InvalidDataException("Invalid verified inbound message.");
        _ = PeppolIdentifiers.ParticipantId(message.Sender);
        _ = PeppolIdentifiers.ParticipantId(message.Receiver);
        _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        if (!await _routing.IsServicedAsync(message.Receiver, message.Capability, ct).ConfigureAwait(false))
            throw new UnservicedRecipientException(message.Id);
        var responseKind = PeppolResponseRulesProfile.Kind(message.Capability);
        if (responseKind == 111 && _responses is null || responseKind == 71 && _messageResponses is null)
            throw new InvalidOperationException("A correlated response archive is required for this response profile.");
        await _inbox.StoreAsync(message, ct).ConfigureAwait(false);
        if (responseKind == 111)
            await _responses!.StoreAuthenticatedAsync(message, ct).ConfigureAwait(false);
        if (responseKind == 71)
            await _messageResponses!.StoreAuthenticatedAsync(message, ct).ConfigureAwait(false);
        return verified;
    }
}
