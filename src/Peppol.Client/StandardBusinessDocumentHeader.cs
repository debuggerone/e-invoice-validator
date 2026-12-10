// Wraps messages in a Standard Business Document Header and hashes payloads.

using System.Security.Cryptography;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Compatibility entry point for integrated Peppol SBDH generation.</summary>
public static class StandardBusinessDocumentHeader
{
    public static byte[] Wrap(Message message) => PeppolSbdh.Wrap(message, DateTimeOffset.UtcNow);

    public static string Sha256Hex(ReadOnlySpan<byte> payload) =>
        Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
}
