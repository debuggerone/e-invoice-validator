using Peppol.Core;
namespace Peppol.Client;
public sealed class Client(IDiscovery discovery,ITransport transport) {
 public async Task<Receipt> SendAsync(Message message,CancellationToken ct=default) {
  ArgumentNullException.ThrowIfNull(message);
  ct.ThrowIfCancellationRequested();
  static void Required(string value,string name) {
   if(string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing "+name,name);
  }
  static void ValidateParticipant(Participant participant,string name) {
   ArgumentNullException.ThrowIfNull(participant,name);
   Required(participant.Scheme,name+".Scheme");
   Required(participant.Value,name+".Value");
  }
  Required(message.Id,nameof(message.Id));
  ValidateParticipant(message.Sender,nameof(message.Sender));
  ValidateParticipant(message.Receiver,nameof(message.Receiver));
  ArgumentNullException.ThrowIfNull(message.Capability);
  Required(message.Capability.DocumentType,nameof(message.Capability.DocumentType));
  Required(message.Capability.Process,nameof(message.Capability.Process));
  if(message.Payload is null || message.Payload.Length==0) throw new ArgumentException("Missing payload",nameof(message));
  var endpoint=await discovery.ResolveAsync(message.Receiver,message.Capability,ct);
  ct.ThrowIfCancellationRequested();
  if(endpoint is null || endpoint.Address is null || !endpoint.Address.IsAbsoluteUri ||
     endpoint.Address.Scheme!=Uri.UriSchemeHttps || string.IsNullOrEmpty(endpoint.Address.Host) ||
     endpoint.Address.UserInfo.Length!=0 || endpoint.Address.Fragment.Length!=0 ||
     string.IsNullOrWhiteSpace(endpoint.TransportProfile) || endpoint.Certificate is null || endpoint.Certificate.Length==0)
   throw new InvalidOperationException("Invalid endpoint metadata");
  var receipt=await transport.SendAsync(message,endpoint,ct);
  if(receipt is null || !string.Equals(receipt.MessageId,message.Id,StringComparison.Ordinal) ||
     string.IsNullOrWhiteSpace(receipt.Evidence))
   throw new InvalidOperationException("Missing or mismatched transport receipt");
  return receipt;
 }
}
