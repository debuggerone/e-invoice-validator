// Discovers recipient capabilities and sends Peppol messages through a transport.

using Peppol.Core;
namespace Peppol.Client;

public sealed class Client(IDiscovery discovery, ITransport transport)
{
    private readonly Func<Message, Endpoint, bool>? _satisfiesEndpointPolicy;

    public Client(IDiscovery discovery, ITransport transport, Func<Message, Endpoint, bool> satisfiesEndpointPolicy)
        : this(discovery, transport) =>
        _satisfiesEndpointPolicy = satisfiesEndpointPolicy ?? throw new ArgumentNullException(nameof(satisfiesEndpointPolicy));

    public async Task<Receipt> SendAsync(Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ct.ThrowIfCancellationRequested();
        static void Required(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Missing " + name, name);
        }
        static void ValidateParticipant(Participant participant, string name)
        {
            ArgumentNullException.ThrowIfNull(participant, name);
            _ = PeppolIdentifiers.ParticipantId(participant);
        }
        Required(message.Id, nameof(message.Id));
        ValidateParticipant(message.Sender, nameof(message.Sender));
        ValidateParticipant(message.Receiver, nameof(message.Receiver));
        ArgumentNullException.ThrowIfNull(message.Capability);
        _ = PeppolIdentifiers.DocumentTypeId(message.Capability);
        _ = PeppolIdentifiers.ProcessId(message.Capability);
        if (message.Payload is null || message.Payload.Length == 0)
            throw new ArgumentException("Missing payload", nameof(message));
        var endpoint = await discovery.ResolveAsync(message.Receiver, message.Capability, ct);
        ct.ThrowIfCancellationRequested();
        if (endpoint is null || endpoint.Address is null || !endpoint.Address.IsAbsoluteUri ||
           endpoint.Address.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(endpoint.Address.Host) ||
           endpoint.Address.UserInfo.Length != 0 || endpoint.Address.Fragment.Length != 0 ||
           string.IsNullOrWhiteSpace(endpoint.TransportProfile) || endpoint.Certificate is null || endpoint.Certificate.Length == 0)
            throw new InvalidOperationException("Invalid endpoint metadata");
        if ((endpoint.RequiresBusinessLevelSignature || !string.IsNullOrEmpty(endpoint.MinimumAuthenticationLevel)) &&
            _satisfiesEndpointPolicy?.Invoke(message, endpoint) != true)
            throw new InvalidOperationException("The selected endpoint requires a configured business-level policy.");
        var receipt = await transport.SendAsync(message, endpoint, ct);
        if (receipt is null || !string.Equals(receipt.MessageId, message.Id, StringComparison.Ordinal) ||
           string.IsNullOrWhiteSpace(receipt.Evidence))
            throw new InvalidOperationException("Missing or mismatched transport receipt");
        return receipt;
    }
}
