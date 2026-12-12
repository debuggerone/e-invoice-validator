// Connects Peppol message sending to the AS4 transport.

using Peppol.Core;
using EInvoice.Validation;

namespace Peppol.Client;

/// <summary>Durable client for the supported Peppol AS4 over HTTPS transport.</summary>
public sealed class PeppolAs4Client
{
    private readonly PersistentOutbox _outbox;
    private readonly Client _client;
    private readonly As4Transport _transport;
    private readonly As4DeliveryReconciliation _reconciliation;
    private readonly OpenPeppolCodeLists _codeLists;
    private readonly PeppolBillingValidation _billing;
    private readonly PeppolSelfBillingValidation? _selfBilling;
    private readonly PeppolXRechnungValidation? _xrechnung;
    private readonly PeppolResponseRules? _responses;
    private readonly PeppolReportingRules? _reporting;
    private readonly Participant? _reportingAuthority;
    public string? SenderAccessPointId => _transport.SenderAccessPointId;
    internal bool UsesOutbox(PersistentOutbox outbox) => ReferenceEquals(_outbox, outbox);

    public PeppolAs4Client(IDiscovery discovery, As4Transport transport, PersistentOutbox outbox, string codeListDirectory, string billingRulePackageRoot,
        PeppolStatisticsJournal? statistics = null, string? responseRulePackageRoot = null,
        string? reportingRulePackageRoot = null, Participant? reportingAuthority = null)
        : this(discovery, transport, outbox, codeListDirectory, billingRulePackageRoot, statistics,
            responseRulePackageRoot, reportingRulePackageRoot, reportingAuthority, null, null) { }

    public PeppolAs4Client(IDiscovery discovery, As4Transport transport, PersistentOutbox outbox, string codeListDirectory,
        string billingRulePackageRoot, PeppolStatisticsJournal? statistics, string? responseRulePackageRoot,
        string? reportingRulePackageRoot, Participant? reportingAuthority, Func<Message, Endpoint, bool>? satisfiesEndpointPolicy)
        : this(discovery, transport, outbox, codeListDirectory, billingRulePackageRoot, statistics,
            responseRulePackageRoot, reportingRulePackageRoot, reportingAuthority, satisfiesEndpointPolicy, null) { }

    public PeppolAs4Client(IDiscovery discovery, As4Transport transport, PersistentOutbox outbox, string codeListDirectory,
        string billingRulePackageRoot, PeppolStatisticsJournal? statistics, string? responseRulePackageRoot,
        string? reportingRulePackageRoot, Participant? reportingAuthority, Func<Message, Endpoint, bool>? satisfiesEndpointPolicy,
        string? selfBillingRulePackageRoot)
        : this(discovery, transport, outbox, codeListDirectory, billingRulePackageRoot, statistics, responseRulePackageRoot,
            reportingRulePackageRoot, reportingAuthority, satisfiesEndpointPolicy, selfBillingRulePackageRoot, null) { }

    public PeppolAs4Client(IDiscovery discovery, As4Transport transport, PersistentOutbox outbox, string codeListDirectory,
        string billingRulePackageRoot, PeppolStatisticsJournal? statistics, string? responseRulePackageRoot,
        string? reportingRulePackageRoot, Participant? reportingAuthority, Func<Message, Endpoint, bool>? satisfiesEndpointPolicy,
        string? selfBillingRulePackageRoot, PeppolXRechnungValidation? xrechnung)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        if (!transport.RetainsSignals)
            throw new ArgumentException("Durable AS4 client requires a persistent signal evidence store.", nameof(transport));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        ArgumentNullException.ThrowIfNull(discovery);
        _client = satisfiesEndpointPolicy is null ? new Client(discovery, transport) : new Client(discovery, transport, satisfiesEndpointPolicy);
        _reconciliation = new As4DeliveryReconciliation(outbox.States, statistics, transport.Signals);
        _codeLists = OpenPeppolCodeLists.Load(codeListDirectory);
        _billing = new PeppolBillingValidation(billingRulePackageRoot);
        _selfBilling = selfBillingRulePackageRoot is null ? null : new PeppolSelfBillingValidation(selfBillingRulePackageRoot);
        _xrechnung = xrechnung;
        _responses = responseRulePackageRoot is null ? null : new PeppolResponseRules(responseRulePackageRoot);
        _reporting = reportingRulePackageRoot is null ? null : new PeppolReportingRules(reportingRulePackageRoot);
        _reportingAuthority = reportingAuthority;
    }

    /// <summary>Stores an idempotent outgoing message and returns its local status.</summary>
    public Task<As4DurableDeliveryState.Snapshot> EnqueueAsync(Message message, CancellationToken cancellationToken = default)
    {
        Validate(message);
        return _outbox.EnqueueAsync(message, cancellationToken);
    }

    /// <summary>Sends a reserved message and authenticates the correlated AS4 receipt.</summary>
    public async Task<Receipt> SendAsync(string messageId, CancellationToken cancellationToken = default)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var activity = PeppolTelemetry.Source.StartActivity("peppol.send");
        var outcome = "error";
        try
        {
            var message = await _outbox.ReadAsync(messageId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Outbox payload is missing.");
            Validate(message);
            var receipt = await _outbox.SendReservedAsync(messageId, _client, _transport, cancellationToken).ConfigureAwait(false);
            outcome = "receipt";
            return receipt;
        }
        finally
        {
            activity?.SetTag("delivery.outcome", outcome);
            PeppolTelemetry.Record("send", outcome, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    /// <summary>Retransmit an uncertain message with the same signed and encrypted bytes after recovery.</summary>
    public async Task<Receipt> RetransmitUncertainAsync(string messageId, CancellationToken cancellationToken = default)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var activity = PeppolTelemetry.Source.StartActivity("peppol.retransmit");
        var outcome = "error";
        try
        {
            var message = await _outbox.ReadAsync(messageId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Outbox payload is missing.");
            Validate(message);
            using var retained = await _transport.Signals!.OpenSubmissionAsync(message,
                () => throw new InvalidOperationException("Retransmission requires previously frozen bytes."), true, cancellationToken).ConfigureAwait(false);
            var receipt = await new DurablePeppolSender(_client, _outbox.States, _transport)
                .SendClaimedAsync(message, true, cancellationToken).ConfigureAwait(false);
            outcome = "receipt";
            return receipt;
        }
        finally
        {
            activity?.SetTag("delivery.outcome", outcome);
            PeppolTelemetry.Record("retransmit", outcome, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private void Validate(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _codeLists.Participants.Validate(message.Sender);
        _codeLists.Participants.Validate(message.Receiver);
        _codeLists.Capabilities.Validate(message.Capability);
        if (PeppolBillingParticipantRules.Applies(message.Capability))
        {
            var result = _billing.Validate(message);
            if (!result.IsValid)
                throw new InvalidDataException("Billing document failed the configured 3.0.22 validation rules.");
        }
        if (PeppolSelfBillingProfile.Applies(message.Capability))
        {
            if (_selfBilling is null)
                throw new InvalidOperationException("Pinned Self-Billing rules are required for sending self-billing documents.");
            if (!_selfBilling.Validate(message).IsValid)
                throw new InvalidDataException("Self-billing document failed the configured rules.");
        }
        if (PeppolXRechnungValidation.Applies(message.Capability))
        {
            if (_xrechnung is null) throw new InvalidOperationException("Pinned XRechnung rules are required for sending XRechnung documents.");
            if (!_xrechnung.Validate(message).IsValid) throw new InvalidDataException("XRechnung document failed the configured rules.");
        }
        var responseKind = PeppolResponseRulesProfile.Kind(message.Capability);
        if (responseKind != 0)
        {
            PeppolResponseRulesProfile.ValidateRouting(message);
            if (_responses is null)
                throw new InvalidOperationException("Pinned response rules are required for sending responses.");
            var result = responseKind == 111 ? _responses.ValidateInvoiceResponse(message.Payload) : _responses.ValidateMessageResponse(message.Payload);
            if (!result.IsValid)
                throw new InvalidDataException("Response failed the configured profile validation rules.");
        }
        if (PeppolReportingDocument.IsStatistics(message))
        {
            if (_reporting is null)
                throw new InvalidOperationException("Pinned reporting rules are required for sending reports.");
            var transaction = PeppolReportingProfile.ValidateRouting(message, _reportingAuthority, SenderAccessPointId);
            var result = transaction ? _reporting.ValidateTransaction(message.Payload) : _reporting.ValidateEndUser(message.Payload);
            if (!result.IsValid)
                throw new InvalidDataException("Report failed the configured reporting profile rules.");
        }
    }

    /// <summary>Returns complete Billing validation diagnostics, including warnings.</summary>
    public Result InspectBilling(Message message) => _billing.Validate(message);

    public Result InspectResponse(Message message)
    {
        if (_responses is null)
            throw new InvalidOperationException("Pinned response rules are required.");
        PeppolResponseRulesProfile.ValidateRouting(message);
        return PeppolResponseRulesProfile.Kind(message.Capability) switch
        {
            111 => _responses.ValidateInvoiceResponse(message.Payload),
            71 => _responses.ValidateMessageResponse(message.Payload),
            _ => throw new ArgumentException("Unsupported response profile.", nameof(message))
        };
    }

    /// <summary>Reads local delivery state by the original ebMS message identifier.</summary>
    public As4DurableDeliveryState.Snapshot? GetStatus(string messageId) => _outbox.States.Read(messageId);

    /// <summary>Reads the endpoint certificate recorded at the original send attempt.</summary>
    public Endpoint GetRecordedEndpoint(string messageId) => _transport.Signals!.ReadEndpoint(messageId);

    public Task<As4DurableDeliveryState.Snapshot> ReconcileReceiptAsync(string messageId, ReadOnlyMemory<byte> signedReceipt,
        IAs4ReceiptVerifier verifier, CancellationToken cancellationToken = default) =>
        _reconciliation.ConfirmReceiptAsync(messageId, signedReceipt, verifier, cancellationToken);

    public Task<As4DurableDeliveryState.Snapshot> ReconcileErrorAsync(string messageId, ReadOnlyMemory<byte> signedError,
        IAs4ErrorVerifier verifier, CancellationToken cancellationToken = default) =>
        _reconciliation.ConfirmRemoteFailureAsync(messageId, signedError, verifier, cancellationToken);

    public Task<As4DurableDeliveryState.Snapshot> ReconcileStoredReceiptAsync(string messageId, IAs4ReceiptVerifier verifier,
        CancellationToken cancellationToken = default) => _reconciliation.ConfirmStoredReceiptAsync(messageId, verifier, cancellationToken);

    public Task<As4DurableDeliveryState.Snapshot> ReconcileStoredErrorAsync(string messageId, IAs4ErrorVerifier verifier,
        CancellationToken cancellationToken = default) => _reconciliation.ConfirmStoredRemoteFailureAsync(messageId, verifier, cancellationToken);
}
