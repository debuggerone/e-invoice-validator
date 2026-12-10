// Compresses and decompresses AS4 payloads.

using System.IO.Compression;

namespace Peppol.Client;

/// <summary>Bounded gzip decompression for authenticated AS4 payload bytes.</summary>
public static class As4PayloadCompression
{
    public static async Task<byte[]> DecompressAsync(ReadOnlyMemory<byte> compressed, int maxOutputBytes,
        CancellationToken cancellationToken = default)
    {
        if (compressed.IsEmpty || maxOutputBytes <= 0)
            throw new ArgumentException("Invalid compressed payload or output limit.");
        using var source = new MemoryStream(compressed.ToArray(), writable: false);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await gzip.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (read > maxOutputBytes - output.Length)
                throw new InvalidDataException("Decompressed AS4 payload exceeds the configured limit.");
            output.Write(buffer, 0, read);
        }
        if (output.Length == 0)
            throw new InvalidDataException("Empty AS4 payload.");
        return output.ToArray();
    }
}
