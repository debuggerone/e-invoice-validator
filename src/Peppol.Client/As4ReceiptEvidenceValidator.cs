// Validates receipt evidence against the sent AS4 message.

using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>
/// Checks SHA-256 non-repudiation reference digests against values captured from
/// the exact outbound signature after its message parts were signed. The caller
/// must ensure the captured set covers the SOAP body and every required MIME
/// part, and use this validator only after authenticating the complete receipt.
/// </summary>
public sealed class As4ReceiptEvidenceValidator : IAs4ReceiptEvidenceValidator
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Eb = "http://docs.oasis-open.org/ebxml-msg/ebms/v3.0/ns/core/200704/";
    private const string Bp = "http://docs.oasis-open.org/ebxml-bp/ebbp-signals-2.0";
    private readonly Dictionary<string, byte[]> _expected;

    public As4ReceiptEvidenceValidator(IReadOnlyDictionary<string, byte[]> expectedDigests)
    {
        ArgumentNullException.ThrowIfNull(expectedDigests);
        _expected = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (uri, digest) in expectedDigests)
        {
            if (string.IsNullOrWhiteSpace(uri) || uri.Any(char.IsControl) || digest is not { Length: 32 })
                throw new ArgumentException("Each signed part requires a URI and SHA-256 digest.", nameof(expectedDigests));
            _expected.Add(uri, (byte[])digest.Clone());
        }
        if (_expected.Count < 2 || !_expected.Keys.Any(uri => uri.StartsWith('#')) ||
            !_expected.Keys.Any(uri => uri.StartsWith("cid:", StringComparison.Ordinal)))
            throw new ArgumentException("A signed SOAP body and at least one signed attachment are required.", nameof(expectedDigests));
    }

    public void Validate(XmlDocument signedReceipt)
    {
        ArgumentNullException.ThrowIfNull(signedReceipt);
        var ns = new XmlNamespaceManager(signedReceipt.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("eb", Eb);
        ns.AddNamespace("bp", Bp);
        ns.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var root = signedReceipt.SelectNodes("/s:Envelope/s:Header/eb:Messaging/eb:SignalMessage/eb:Receipt/bp:NonRepudiationInformation", ns);
        if (root?.Count != 1 || root[0] is not XmlElement nrr)
            throw new CryptographicException("Exactly one non-repudiation evidence element is required.");
        var parts = nrr.SelectNodes("bp:MessagePartNRInformation", ns);
        if (parts is null || parts.Count != _expected.Count)
            throw new CryptographicException("Receipt evidence does not cover the expected parts.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlNode part in parts)
        {
            var references = part.SelectNodes("ds:Reference", ns);
            if (references?.Count != 1 || references[0] is not XmlElement reference)
                throw new CryptographicException("Invalid receipt evidence reference.");
            var uri = reference.GetAttribute("URI");
            if (!seen.Add(uri) || !_expected.TryGetValue(uri, out var expected))
                throw new CryptographicException("Unexpected or duplicate receipt evidence reference.");
            var methods = reference.SelectNodes("ds:DigestMethod", ns);
            var values = reference.SelectNodes("ds:DigestValue", ns);
            if (methods?.Count != 1 || methods[0] is not XmlElement method ||
                method.GetAttribute("Algorithm") != SignedXml.XmlDsigSHA256Url || values?.Count != 1)
                throw new CryptographicException("Unsupported receipt evidence digest.");
            byte[] actual;
            try
            {
                actual = Convert.FromBase64String(values[0]!.InnerText);
            }
            catch (FormatException ex) { throw new CryptographicException("Invalid receipt evidence digest.", ex); }
            if (actual.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(actual, expected))
                throw new CryptographicException("Receipt evidence digest mismatch.");
        }
    }
}
