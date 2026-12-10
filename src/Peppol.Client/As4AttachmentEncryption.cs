// Encrypts AS4 attachments and wraps their content keys.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Peppol.Client;

/// <summary>Encrypted AS4 attachment bytes and RSA-wrapped content-encryption key.</summary>
public sealed record As4EncryptedAttachment(byte[] Ciphertext, byte[] WrappedKey);

/// <summary>
/// AES-128-GCM attachment encryption and RSA-OAEP-SHA256 key transport for the
/// eDelivery AS4 1.14 algorithms. Ciphertext is nonce || ciphertext || tag as
/// required by XML Encryption AES-GCM. This primitive does not add XML Encryption
/// metadata, MIME packaging, signature or recipient certificate validation.
/// </summary>
public static class As4AttachmentEncryption
{
    private const int KeyBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    public static As4EncryptedAttachment Encrypt(ReadOnlySpan<byte> plaintext, X509Certificate2 recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        if (plaintext.IsEmpty)
            throw new ArgumentException("Attachment is empty.", nameof(plaintext));
        using var rsa = recipient.GetRSAPublicKey() ?? throw new CryptographicException("RSA encryption key required.");
        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        try
        {
            var bytes = new byte[checked(NonceBytes + plaintext.Length + TagBytes)];
            RandomNumberGenerator.Fill(bytes.AsSpan(0, NonceBytes));
            using (var cipher = new AesGcm(key, TagBytes))
                cipher.Encrypt(bytes.AsSpan(0, NonceBytes), plaintext, bytes.AsSpan(NonceBytes, plaintext.Length),
                    bytes.AsSpan(NonceBytes + plaintext.Length, TagBytes));
            var wrapped = rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            return new As4EncryptedAttachment(bytes, wrapped);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static byte[] Decrypt(As4EncryptedAttachment encrypted, X509Certificate2 recipient)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        ArgumentNullException.ThrowIfNull(recipient);
        if (encrypted.Ciphertext is null || encrypted.Ciphertext.Length <= NonceBytes + TagBytes ||
            encrypted.WrappedKey is null || encrypted.WrappedKey.Length == 0)
            throw new CryptographicException("Invalid encrypted attachment.");
        using var rsa = recipient.GetRSAPrivateKey() ?? throw new CryptographicException("RSA decryption key required.");
        var key = rsa.Decrypt(encrypted.WrappedKey, RSAEncryptionPadding.OaepSHA256);
        try
        {
            if (key.Length != KeyBytes)
                throw new CryptographicException("Invalid attachment encryption key.");
            var length = encrypted.Ciphertext.Length - NonceBytes - TagBytes;
            var plaintext = new byte[length];
            using var cipher = new AesGcm(key, TagBytes);
            try
            {
                cipher.Decrypt(encrypted.Ciphertext.AsSpan(0, NonceBytes), encrypted.Ciphertext.AsSpan(NonceBytes, length),
                    encrypted.Ciphertext.AsSpan(NonceBytes + length, TagBytes), plaintext);
                return plaintext;
            }
            catch { CryptographicOperations.ZeroMemory(plaintext); throw; }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
