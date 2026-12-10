// Identifies message parts covered by AS4 signatures.

using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace Peppol.Client;

/// <summary>Extracts reference data from an already authenticated AS4 signature.</summary>
public static class As4SignedPartReferences
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";
    private const string Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    /// <summary>
    /// Call only after a complete AS4 verifier has authenticated the signature,
    /// sender, referenced body and all attachments. This function does not
    /// verify cryptography or prove that all required parts were signed.
    /// </summary>
    public static IReadOnlyList<XmlElement> Extract(XmlDocument authenticatedEnvelope)
    {
        ArgumentNullException.ThrowIfNull(authenticatedEnvelope);
        var ns = new XmlNamespaceManager(authenticatedEnvelope.NameTable);
        ns.AddNamespace("s", Soap);
        ns.AddNamespace("wsse", Wsse);
        ns.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);
        var signatures = authenticatedEnvelope.SelectNodes("/s:Envelope/s:Header/wsse:Security/ds:Signature", ns);
        if (signatures?.Count != 1 || authenticatedEnvelope.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).Count != 1 ||
            signatures[0] is not XmlElement signature)
            throw new CryptographicException("Exactly one authenticated AS4 signature is required.");
        var references = signature.SelectNodes("ds:SignedInfo/ds:Reference", ns);
        if (references is null || references.Count is < 2 or > 1000)
            throw new CryptographicException("Signed body and attachments must be referenced.");
        var result = new List<XmlElement>(references.Count);
        foreach (XmlNode reference in references)
        {
            if (reference is not XmlElement element)
                throw new CryptographicException("Invalid AS4 signature reference.");
            // Clone to avoid later mutation of the authenticated envelope changing the evidence.
            result.Add((XmlElement)element.CloneNode(deep: true));
        }
        return result.AsReadOnly();
    }
}
