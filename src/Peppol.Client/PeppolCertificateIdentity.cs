// Extracts and checks identities represented by Peppol certificates.

using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>Extracts one unambiguous certificate Subject Common Name for AP identity binding.</summary>
public static class PeppolCertificateIdentity
{
    /// <summary>Combines the configured trust policy and subject-CN extraction for an AP identity callback.</summary>
    public static Func<X509Certificate2, string> ValidatedAccessPoint(PeppolCertificateTrustPolicy trust)
    {
        ArgumentNullException.ThrowIfNull(trust);
        return certificate => { trust.Validate(certificate); return AccessPointSubjectCommonName(certificate); };
    }

    public static string AccessPointSubjectCommonName(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        try
        {
            var reader = new AsnReader(certificate.SubjectName.RawData, AsnEncodingRules.DER);
            var subject = reader.ReadSequence();
            string? name = null;
            while (subject.HasData)
            {
                var rdn = subject.ReadSetOf();
                while (rdn.HasData)
                {
                    var attribute = rdn.ReadSequence();
                    var oid = attribute.ReadObjectIdentifier();
                    if (oid == "2.5.4.3")
                    {
                        if (name is not null)
                            throw new CryptographicException("Certificate contains multiple common names.");
                        var tag = attribute.PeekTag();
                        if (tag.TagClass != TagClass.Universal)
                            throw new CryptographicException("Unsupported common name encoding.");
                        var encoding = (UniversalTagNumber)tag.TagValue;
                        if (encoding is not (UniversalTagNumber.UTF8String or UniversalTagNumber.PrintableString or UniversalTagNumber.IA5String or UniversalTagNumber.BMPString))
                            throw new CryptographicException("Unsupported common name encoding.");
                        name = attribute.ReadCharacterString(encoding);
                    }
                    else
                        _ = attribute.ReadEncodedValue();
                    attribute.ThrowIfNotEmpty();
                }
            }
            reader.ThrowIfNotEmpty();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Any(char.IsControl))
                throw new CryptographicException("Certificate has no usable common name.");
            return name;
        }
        catch (AsnContentException ex) { throw new CryptographicException("Invalid certificate subject encoding.", ex); }
    }
}
