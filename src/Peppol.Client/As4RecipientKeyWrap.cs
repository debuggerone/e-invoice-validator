// Wraps and unwraps AS4 content keys for recipient certificates.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>
/// RSA-OAEP-SHA256 key wrapping for an optional, negotiated encrypted payload.
/// This is not an implementation of the Peppol AS4 WS-Security XML Encryption
/// wire format. Never send this proprietary container to an AS4 peer.
/// </summary>
public static class As4RecipientKeyWrap
{
    public static byte[] Wrap(ReadOnlySpan<byte> contentKey, X509Certificate2 recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        if (contentKey.Length != As4AesGcm.KeySize)
            throw new ArgumentException("Expected a 256-bit content key", nameof(contentKey));
        using var rsa = recipient.GetRSAPublicKey()
            ?? throw new CryptographicException("RSA recipient certificate required");
        return rsa.Encrypt(contentKey.ToArray(), RSAEncryptionPadding.OaepSHA256);
    }

    public static byte[] Unwrap(ReadOnlySpan<byte> wrappedKey, X509Certificate2 recipientWithPrivateKey)
    {
        ArgumentNullException.ThrowIfNull(recipientWithPrivateKey);
        using var rsa = recipientWithPrivateKey.GetRSAPrivateKey()
            ?? throw new CryptographicException("Recipient private key required");
        var key = rsa.Decrypt(wrappedKey.ToArray(), RSAEncryptionPadding.OaepSHA256);
        if (key.Length != As4AesGcm.KeySize)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new CryptographicException("Invalid content key size");
        }
        return key;
    }
}
