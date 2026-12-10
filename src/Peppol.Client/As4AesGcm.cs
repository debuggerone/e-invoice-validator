// Encrypts and decrypts AS4 data using AES-GCM.

using System.Security.Cryptography;

namespace Peppol.Client;

/// <summary>
/// Authenticated encryption primitive for a separately negotiated AS4 extension.
/// Caller supplies a fresh, securely established 256-bit key. This does not
/// implement ML-KEM or Peppol AS4 wire security by itself.
/// </summary>
public static class As4AesGcm
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> associatedData)
    {
        if (key.Length != KeySize)
            throw new ArgumentException("AES-256 key must be 32 bytes", nameof(key));
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
        byte[] result = new byte[NonceSize + TagSize + ciphertext.Length];
        nonce.CopyTo(result, 0);
        tag.CopyTo(result, NonceSize);
        ciphertext.CopyTo(result, NonceSize + TagSize);
        CryptographicOperations.ZeroMemory(ciphertext);
        return result;
    }

    public static byte[] Decrypt(ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> associatedData)
    {
        if (key.Length != KeySize)
            throw new ArgumentException("AES-256 key must be 32 bytes", nameof(key));
        if (envelope.Length < NonceSize + TagSize)
            throw new ArgumentException("Invalid encrypted envelope", nameof(envelope));
        var nonce = envelope[..NonceSize];
        var tag = envelope.Slice(NonceSize, TagSize);
        var ciphertext = envelope[(NonceSize + TagSize)..];
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }
}
