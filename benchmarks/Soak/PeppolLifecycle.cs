// Exercises durable Peppol delivery and uncertain-outcome recovery using synthetic transport.
using Peppol.Client;
using Peppol.Core;

internal static class PeppolLifecycle
{
    public static async Task RunAsync(string scratch)
    {
        var root = Path.Combine(scratch, "peppol-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = new As4DurableDeliveryState(root);
            var transport = new Transport();
            var sender = new DurablePeppolSender(new Client(new Discovery(), transport), state, new Trust());
            var message = new Message("soak-" + Guid.NewGuid().ToString("N"), new Participant("iso6523-actorid-upis", "0088:123"),
                new Participant("iso6523-actorid-upis", "0088:456"), new Capability("invoice", "billing"), [1]);
            await sender.SendAsync(message);
            if (state.Read(message.Id)?.State != As4DurableDeliveryState.Status.Delivered || transport.Attempts != 1)
                throw new InvalidDataException("Peppol delivery state was not retained");
            var rejected = false;
            try { await sender.SendAsync(message); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected || transport.Attempts != 1) throw new InvalidDataException("Peppol duplicate was sent");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private sealed class Discovery : IDiscovery
    {
        public Task<Endpoint> ResolveAsync(Participant participant, Capability capability, CancellationToken ct) =>
            Task.FromResult(new Endpoint(new Uri("https://example.test/as4"), "profile", [1]));
    }
    private sealed class Transport : ITransport
    {
        public int Attempts { get; private set; }
        public Task<Receipt> SendAsync(Message message, Endpoint endpoint, CancellationToken ct)
        {
            Attempts++;
            return Task.FromResult(new Receipt(message.Id, "synthetic evidence"));
        }
    }
    private sealed class Trust : IReceiptTrustPolicy
    {
        public Task VerifyAsync(Message message, Receipt receipt, CancellationToken ct) => Task.CompletedTask;
    }
}
