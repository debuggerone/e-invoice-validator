// Loads private keys used for Peppol message security.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>Loads an operator-selected private key for use with RotatingCertificateProvider.</summary>
public static class PeppolPrivateKeySource
{
    /// <summary>Uses the OS certificate store, including provider-backed nonexportable keys.</summary>
    public static X509Certificate2 FromStore(StoreLocation location, string leafSha256)
    {
        if (string.IsNullOrWhiteSpace(leafSha256) || leafSha256.Length != 64 || !leafSha256.All(char.IsAsciiHexDigit))
            throw new ArgumentException("Expected a SHA-256 leaf fingerprint.", nameof(leafSha256));
        using var store = new X509Store(StoreName.My, location);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificates = store.Certificates;
        X509Certificate2? selected = null;
        try
        {
            foreach (var certificate in certificates)
            {
                if (!string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), leafSha256, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (selected is not null || !certificate.HasPrivateKey)
                    throw new CryptographicException("Ambiguous or unavailable Peppol private key.");
                selected = certificate;
            }
            return selected ?? throw new CryptographicException("Selected Peppol certificate is missing.");
        }
        catch { selected = null; throw; }
        finally
        {
            foreach (var certificate in certificates)
                if (!ReferenceEquals(certificate, selected))
                    certificate.Dispose();
        }
    }

    /// <summary>Loads a private PKCS#12 from secret mounts. Pass the exact password characters.</summary>
    public static X509Certificate2 FromPkcs12(ReadOnlySpan<byte> pkcs12, ReadOnlySpan<char> password)
    {
        if (pkcs12.IsEmpty || pkcs12.Length > 1024 * 1024)
            throw new ArgumentException("Invalid PKCS#12 size.", nameof(pkcs12));
        var certificates = X509CertificateLoader.LoadPkcs12Collection(pkcs12, password, X509KeyStorageFlags.EphemeralKeySet);
        X509Certificate2? selected = null;
        try
        {
            foreach (var certificate in certificates)
            {
                if (!certificate.HasPrivateKey)
                    continue;
                if (selected is not null)
                    throw new CryptographicException("PKCS#12 must identify one private key.");
                selected = certificate;
            }
            return selected ?? throw new CryptographicException("PKCS#12 contains no private key.");
        }
        catch { selected = null; throw; }
        finally
        {
            foreach (var certificate in certificates)
                if (!ReferenceEquals(certificate, selected))
                    certificate.Dispose();
        }
    }
}
