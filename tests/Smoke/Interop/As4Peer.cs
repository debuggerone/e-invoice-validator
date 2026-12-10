// Exercises real AS4 messages with an independently supplied localhost peer.

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Peppol.Client;
using Peppol.Core;

namespace SmokeCases.Interop;

internal static class As4Peer
{
    private const string Password = "interop-only";
    private const string Process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
    private const string Document = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1";
    private static readonly Participant Sender = new("iso6523-actorid-upis", "9915:TESTSENDER");
    private static readonly Participant Receiver = new("iso6523-actorid-upis", "9915:TESTRECEIVER");
    private static readonly Capability Billing = new(Document, Process);

    private static X509Certificate2 LoadKey(string path) => X509CertificateLoader.LoadPkcs12FromFile(path, Password);
    private static X509Certificate2 LoadCert(string path) => X509CertificateLoader.LoadCertificateFromFile(path);
    private static void CheckPeer(X509Certificate2 actual, X509Certificate2 expected)
    {
        if (!CryptographicOperations.FixedTimeEquals(actual.RawData, expected.RawData))
            throw new CryptographicException("Independent peer certificate pin mismatch.");
    }

    public static async Task SendAsync(string keyPath, string peerCertPath, string address, string invoicePath, string work)
    {
        using var key = LoadKey(keyPath);
        using var peer = LoadCert(peerCertPath);
        var evidence = new As4ReceiptEvidenceStore(Path.Combine(work, "sent-evidence"));
        var protector = new PeppolAs4WireProtector(key, evidence);
        var participants = new PeppolParticipantRegistry(["9915"]);
        string Identify(X509Certificate2 cert) { CheckPeer(cert, peer); return PeppolCertificateIdentity.AccessPointSubjectCommonName(cert); }
        var factory = new PeppolProtectedPackageFactory(PeppolCertificateIdentity.AccessPointSubjectCommonName(key), Identify, protector, participants);
        var message = new Message(Guid.NewGuid().ToString("N") + "@interop.test", Sender, Receiver, Billing, File.ReadAllBytes(invoicePath)) { SenderCountry = "AT" };
        var endpoint = new Endpoint(new Uri(address), VerifiedSmpMetadata.As4Profile, peer.RawData);
        using var content = await factory.CreateAsync(message, endpoint, CancellationToken.None);
        File.WriteAllBytes(Path.Combine(work, "dotnet-request.mime"), await content.ReadAsByteArrayAsync());
        File.WriteAllText(Path.Combine(work, "dotnet-content-type.txt"), content.Headers.ContentType?.ToString() ?? "");
        // Localhost HTTP is confined to this interop harness; production transport requires HTTPS.
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        using var response = await client.PostAsync(endpoint.Address, content);
        var bytes = await As4HttpResponseReader.ReadAsync(response);
        File.WriteAllBytes(Path.Combine(work, "phase4-response.xml"), bytes);
        var verifier = new As4SignedReceiptVerifier(peer, cert => CheckPeer(cert, peer), new As4ReceiptEvidenceValidator(evidence.Read(message.Id)));
        await As4ReceiptValidation.ValidateAsync(verifier, bytes, message.Id);
        Console.WriteLine("Independent peer accepted signed and encrypted AS4 and returned a verified receipt.");
    }

    // The test inputs and certificates are synthetic; retain the exact verifier
    // exception so an interop failure is diagnosable without weakening the host.
    private sealed class DiagnosticVerifier(IInboundMessageVerifierWithDiagnostics inner, string work, X509Certificate2 recipient) : IInboundMessageVerifierWithDiagnostics
    {
        public async Task<VerifiedInboundMessage> VerifyWithDiagnosticsAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken)
        {
            File.WriteAllBytes(Path.Combine(work, "phase4-request.mime"), package.ToArray());
            File.WriteAllText(Path.Combine(work, "phase4-content-type.txt"), contentType);
            try
            {
                var parsed = As4MimeReader.Parse(package, contentType);
                var plaintext = As4EncryptedAttachmentReader.Decrypt(parsed, recipient);
                File.WriteAllBytes(Path.Combine(work, "phase4-decrypted.gz"), plaintext);
                CryptographicOperations.ZeroMemory(plaintext);
            }
            catch (Exception ex) { Console.Error.WriteLine("Synthetic decryption diagnostic: " + ex); }
            try { return await inner.VerifyWithDiagnosticsAsync(package, contentType, cancellationToken); }
            catch (Exception ex) { Console.Error.WriteLine(ex); throw; }
        }
        public async Task<Message> VerifyAsync(ReadOnlyMemory<byte> package, string contentType, CancellationToken cancellationToken) =>
            (await VerifyWithDiagnosticsAsync(package, contentType, cancellationToken)).Message;
    }

    public static async Task ReceiveAsync(string keyPath, string peerCertPath, string listen, string rules, string codeLists, string work, bool expectDuplicate = false)
    {
        using var key = LoadKey(keyPath);
        using var peer = LoadCert(peerCertPath);
        var ownAp = PeppolCertificateIdentity.AccessPointSubjectCommonName(key);
        string Identify(X509Certificate2 cert) { CheckPeer(cert, peer); return PeppolCertificateIdentity.AccessPointSubjectCommonName(cert); }
        var signature = new As4SignedMessageVerifier(Identify, ownAp);
        var lists = OpenPeppolCodeLists.Load(codeLists);
        var verifier = new PeppolInboundMessageVerifier(key, signature, lists.Participants,
            capabilities: lists.Capabilities, billing: new PeppolBillingValidation(rules), codeListDirectory: codeLists);
        var routing = new FileInboundRoutingPolicy(Path.Combine(work, "routing"));
        routing.Grant(Receiver, Billing);
        var inbox = new FileInbox(Path.Combine(work, "inbox"));
        var receive = new IncomingMessageReceiver(new DiagnosticVerifier(verifier, work, key), inbox, routing);
        var receipts = new PeppolReceiptFactory(key, key, signature);
        var ingress = new AccessPointIngress(receive, receipts, receiptEvidence: new InboundReceiptEvidenceStore(Path.Combine(work, "received-evidence")));
        var handler = new AccessPointHttpHandler(ingress, new PeppolSignedErrorFactory(key));
        using var listener = new HttpListener();
        listener.Prefixes.Add(listen);
        listener.Start();
        Console.WriteLine("READY");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
        await handler.HandleAsync(context, timeout.Token);
        if (expectDuplicate)
        {
            var duplicate = await listener.GetContextAsync().WaitAsync(timeout.Token);
            await handler.HandleAsync(duplicate, timeout.Token);
        }
        if (!Directory.EnumerateFiles(Path.Combine(work, "inbox"), "*.json").Any())
            throw new InvalidDataException("Independent peer did not deliver an authenticated message.");
        if (expectDuplicate && Directory.EnumerateFiles(Path.Combine(work, "inbox"), "*.json").Count() != 1)
            throw new InvalidDataException("A repeated independent AS4 message created another inbox record.");
        Console.WriteLine("Independent peer's signed and encrypted AS4 was authenticated and acknowledged.");
    }
}
