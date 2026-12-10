// Defines participants, capabilities, messages, and transport contracts.

namespace Peppol.Core;

public sealed record Participant(string Scheme, string Value);
public sealed record Capability(string DocumentType, string Process)
{
    public string DocumentTypeScheme { get; init; } = "busdox-docid-qns";
    public string ProcessScheme { get; init; } = "cenbii-procid-ubl";
}
public sealed record Endpoint(Uri Address, string TransportProfile, byte[] Certificate)
{
    public bool RequiresBusinessLevelSignature
    {
        get; init;
    }
    public string? MinimumAuthenticationLevel
    {
        get; init;
    }
    public string? ServiceDescription
    {
        get; init;
    }
    public string? TechnicalContact
    {
        get; init;
    }
    public string? TechnicalInformation
    {
        get; init;
    }
}
public sealed record Message(string Id, Participant Sender, Participant Receiver, Capability Capability, byte[] Payload)
{
    /// <summary>Business sender's country, as supplied by the sender or authenticated in the SBDH.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SenderCountry
    {
        get; init;
    }
}
public sealed record Receipt(string MessageId, string Evidence);
public interface IDiscovery
{
    Task<Endpoint> ResolveAsync(Participant participant, Capability capability, CancellationToken ct);
}
public interface ITransport
{
    Task<Receipt> SendAsync(Message message, Endpoint endpoint, CancellationToken ct);
}
public interface IInbox
{
    Task StoreAsync(Message message, CancellationToken ct);
}
