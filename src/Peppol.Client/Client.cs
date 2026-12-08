using Peppol.Core;
namespace Peppol.Client;
public sealed class Client(IDiscovery discovery,ITransport transport) {
 public async Task<Receipt> SendAsync(Message message,CancellationToken ct=default) {
  var endpoint=await discovery.ResolveAsync(message.Receiver,message.Capability,ct);
  if(endpoint.Address.Scheme!="https" || endpoint.Certificate.Length==0) throw new InvalidOperationException("Untrusted endpoint metadata");
  return await transport.SendAsync(message,endpoint,ct);
 }
}