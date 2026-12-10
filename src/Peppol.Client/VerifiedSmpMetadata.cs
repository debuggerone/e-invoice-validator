// Verifies signed SMP metadata and publication data.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Xml;
using Peppol.Core;
using Peppol.Discovery;

namespace Peppol.Client;

/// <summary>
/// Selects an AS4 endpoint from whole-document signed SMP metadata. Certificate
/// validation is an explicit required policy supplied by the deployment for each
/// trust role. Redirects and unsupported or ambiguous metadata fail closed.
/// </summary>
public sealed class VerifiedSmpMetadata : ISignedSmpMetadataVerifier, ISmpPublicationValidator
{
    public const string As4Profile = "peppol-transport-as4-v2_0";
    private const string Smp = "http://busdox.org/serviceMetadata/publishing/1.0/";
    private const string Identifiers = "http://busdox.org/transport/identifiers/1.0/";
    private const string Addressing = "http://www.w3.org/2005/08/addressing";
    private readonly Action<X509Certificate2> _validateSigner;
    private readonly Action<X509Certificate2> _validateEndpointCertificate;

    public VerifiedSmpMetadata(Action<X509Certificate2> validateSigner, Action<X509Certificate2> validateEndpointCertificate)
    {
        _validateSigner = validateSigner ?? throw new ArgumentNullException(nameof(validateSigner));
        _validateEndpointCertificate = validateEndpointCertificate ?? throw new ArgumentNullException(nameof(validateEndpointCertificate));
    }

    public Endpoint VerifyAndSelect(ReadOnlyMemory<byte> signedMetadata, Participant participant, Capability capability, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(capability);
        if (now == default)
            throw new ArgumentOutOfRangeException(nameof(now));
        var document = SmpXmlSignature.Verify(signedMetadata, _validateSigner);
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Smp);
        ns.AddNamespace("i", Identifiers);
        ns.AddNamespace("a", Addressing);
        var info = Single(document, "/s:SignedServiceMetadata/s:ServiceMetadata/s:ServiceInformation", ns);
        if (document.SelectNodes("/s:SignedServiceMetadata/s:ServiceMetadata/s:Redirect", ns)?.Count != 0)
            throw new CryptographicException("SMP metadata ambiguously includes a redirect and service information.");
        var recipient = Single(info, "i:ParticipantIdentifier", ns);
        if (!string.Equals(recipient.GetAttribute("scheme"), participant.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(recipient.InnerText, participant.Value, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("SMP participant does not match the requested participant.");
        var documentId = Single(info, "i:DocumentIdentifier", ns);
        if (!string.Equals(documentId.GetAttribute("scheme"), capability.DocumentTypeScheme, StringComparison.Ordinal) ||
            !string.Equals(documentId.InnerText, capability.DocumentType, StringComparison.Ordinal))
            throw new CryptographicException("SMP document type does not match the request.");
        var processes = info.SelectNodes("s:ProcessList/s:Process", ns);
        var candidates = new List<XmlElement>();
        if (processes is not null)
        {
            foreach (XmlNode node in processes)
            {
                if (node is not XmlElement process)
                    continue;
                var processId = Single(process, "i:ProcessIdentifier", ns);
                if (!string.Equals(processId.GetAttribute("scheme"), capability.ProcessScheme, StringComparison.Ordinal) ||
                    !string.Equals(processId.InnerText, capability.Process, StringComparison.Ordinal))
                    continue;
                var endpoints = process.SelectNodes("s:ServiceEndpointList/s:Endpoint", ns);
                if (endpoints is null)
                    continue;
                foreach (XmlNode endpoint in endpoints)
                    if (endpoint is XmlElement element && element.GetAttribute("transportProfile") == As4Profile && IsActive(element, ns, now))
                        candidates.Add(element);
            }
        }
        if (candidates.Count != 1)
            throw new CryptographicException("SMP metadata has no unique active AS4 endpoint.");
        var selected = candidates[0];
        var addressText = Single(selected, "a:EndpointReference/a:Address", ns).InnerText;
        if (!Uri.TryCreate(addressText, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps || address.Port != 443 ||
            string.IsNullOrEmpty(address.Host) || !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Fragment))
            throw new CryptographicException("Invalid AS4 endpoint URL.");
        byte[] der;
        try
        {
            der = Convert.FromBase64String(Single(selected, "s:Certificate", ns).InnerText);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid AS4 endpoint certificate.", ex); }
        using var certificate = X509CertificateLoader.LoadCertificate(der);
        _validateEndpointCertificate(certificate);
        var requiresSignature = Single(selected, "s:RequireBusinessLevelSignature", ns).InnerText.Trim() switch
        {
            "true" or "1" => true,
            "false" or "0" => false,
            _ => throw new CryptographicException("Invalid business-signature requirement.")
        };
        return new Endpoint(address, As4Profile, der)
        {
            RequiresBusinessLevelSignature = requiresSignature,
            MinimumAuthenticationLevel = OptionalText(selected, "s:MinimumAuthenticationLevel", ns),
            ServiceDescription = Single(selected, "s:ServiceDescription", ns).InnerText,
            TechnicalContact = Single(selected, "s:TechnicalContactUrl", ns).InnerText,
            TechnicalInformation = OptionalText(selected, "s:TechnicalInformationUrl", ns)
        };
    }

    /// <summary>Publication requires an active AS4 endpoint and a signer policy bound to the publisher's identity.</summary>
    public void Validate(ReadOnlyMemory<byte> signedMetadata, Participant participant, Capability capability) =>
        _ = VerifyAndSelect(signedMetadata, participant, capability, DateTimeOffset.UtcNow);

    private static XmlElement Single(XmlNode parent, string xpath, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(xpath, ns);
        if (nodes?.Count != 1 || nodes[0] is not XmlElement result)
            throw new CryptographicException("Missing or ambiguous SMP metadata element: " + xpath);
        return result;
    }

    private static string? OptionalText(XmlElement parent, string path, XmlNamespaceManager ns)
    {
        var nodes = parent.SelectNodes(path, ns);
        return nodes?.Count switch
        {
            0 or null => null,
            1 => nodes[0]!.InnerText,
            _ => throw new CryptographicException("Duplicate SMP endpoint element: " + path)
        };
    }

    private static bool IsActive(XmlElement endpoint, XmlNamespaceManager ns, DateTimeOffset now)
    {
        var start = OptionalDate(endpoint, "s:ServiceActivationDate", ns, true);
        var end = OptionalDate(endpoint, "s:ServiceExpirationDate", ns, false);
        if (start is not null && end is not null && start >= end)
            throw new CryptographicException("Invalid SMP endpoint validity period.");
        return (start is null || now >= start) && (end is null || now < end);
    }

    private static DateTimeOffset? OptionalDate(XmlElement parent, string xpath, XmlNamespaceManager ns, bool activation)
    {
        var nodes = parent.SelectNodes(xpath, ns);
        if (nodes is null || nodes.Count == 0)
            return null;
        if (nodes.Count != 1 || nodes[0] is not XmlElement value)
            throw new CryptographicException("Invalid SMP endpoint validity date.");
        try
        {
            var text = value.InnerText.Trim();
            // An unzoned xs:dateTime spans offsets -14:00 through +14:00.
            // Accept only when every possible interpretation is within the interval.
            if (!Regex.IsMatch(text, @"(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant))
                text += activation ? "-14:00" : "+14:00";
            return XmlConvert.ToDateTimeOffset(text);
        }
        catch (FormatException ex) { throw new CryptographicException("Invalid SMP endpoint validity date.", ex); }
    }
}
