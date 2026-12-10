// Checks metadata signed by an independently running SMP using synthetic certificates.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Peppol.Client;
using Peppol.Core;

namespace SmokeCases.Interop;

internal static class SmpPeer
{
    public static void Verify(string metadataPath, string signerPath, string recipientPath)
    {
        using var signer = X509CertificateLoader.LoadCertificateFromFile(signerPath);
        using var recipient = X509CertificateLoader.LoadCertificateFromFile(recipientPath);
        static void Pin(X509Certificate2 actual, X509Certificate2 expected)
        {
            if (!CryptographicOperations.FixedTimeEquals(actual.RawData, expected.RawData))
                throw new CryptographicException("Independent SMP certificate pin mismatch.");
        }
        var verifier = new VerifiedSmpMetadata(cert => Pin(cert, signer), cert => Pin(cert, recipient));
        var participant = new Participant("iso6523-actorid-upis", "9915:TESTRECEIVER");
        var capability = new Capability("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1",
            "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0");
        var xml = File.ReadAllBytes(metadataPath);
        var result = verifier.VerifyAndSelect(xml, participant, capability, DateTimeOffset.UtcNow);
        if (result.Address.AbsoluteUri != "https://as4.interop.invalid/" || !result.Certificate.AsSpan().SequenceEqual(recipient.RawData))
            throw new InvalidDataException("Independent SMP did not return the configured endpoint and certificate.");
        var refused = false;
        try { verifier.VerifyAndSelect(xml, new Participant("iso6523-actorid-upis", "9915:OTHER"), capability, DateTimeOffset.UtcNow); }
        catch (CryptographicException) { refused = true; }
        if (!refused) throw new InvalidDataException("Independent SMP metadata was accepted for a different participant.");
        var tampered = System.Text.Encoding.UTF8.GetString(xml).Replace("9915:TESTRECEIVER", "9915:TESTRECEIVEX", StringComparison.OrdinalIgnoreCase);
        if (tampered == System.Text.Encoding.UTF8.GetString(xml)) throw new InvalidDataException("Synthetic SMP participant was not present.");
        refused = false;
        try { verifier.VerifyAndSelect(System.Text.Encoding.UTF8.GetBytes(tampered), participant, capability, DateTimeOffset.UtcNow); }
        catch (CryptographicException) { refused = true; }
        if (!refused) throw new InvalidDataException("Modified independent SMP metadata was accepted.");
        var wrongTrust = new VerifiedSmpMetadata(cert => Pin(cert, recipient), cert => Pin(cert, recipient));
        refused = false;
        try { wrongTrust.VerifyAndSelect(xml, participant, capability, DateTimeOffset.UtcNow); }
        catch (CryptographicException) { refused = true; }
        if (!refused) throw new InvalidDataException("Independent SMP metadata was accepted under the wrong signer certificate.");
        Console.WriteLine("Independent SMP signed metadata verified, including participant binding.");
    }
}
