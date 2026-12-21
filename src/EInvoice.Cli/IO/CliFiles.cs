using System.Globalization;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;

internal static class CliFiles
{
    internal static byte[] ReadInput(string path, int limit = 40_000_000)
    {
        if (limit is < 1 or > XmlInputLimits.HardMaxBytes) throw new ArgumentOutOfRangeException(nameof(limit));
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > limit)
            throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
        var bytes = new byte[checked((int)input.Length)];
        int filled = 0, read;
        while (filled < bytes.Length && (read = input.Read(bytes, filled, bytes.Length - filled)) != 0)
            filled += read;
        if (filled < bytes.Length)
        {
            Array.Resize(ref bytes, filled);
            return bytes;
        }
        int next = input.ReadByte();
        if (next < 0)
            return bytes;
        if (bytes.Length == limit)
            throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
        using var output = new MemoryStream();
        output.Write(bytes);
        output.WriteByte((byte)next);
        var buffer = new byte[65536];
        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + read > limit)
                throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    internal static async Task<byte[]> ReadStandardInputAsync(int maximum)
    {
        var configured = Environment.GetEnvironmentVariable("EINVOICE_STDIN_TIMEOUT_SECONDS");
        var seconds = 30;
        if (configured is not null && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 1 or > 300))
            throw new InvalidDataException("EINVOICE_STDIN_TIMEOUT_SECONDS must be between 1 and 300.");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var input = Console.OpenStandardInput();
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        int count;
        while ((count = await input.ReadAsync(chunk.AsMemory(), deadline.Token).AsTask().WaitAsync(deadline.Token)) != 0)
        {
            if (buffer.Length + count > maximum) throw new InvalidDataException("Input exceeds its byte limit.");
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    internal static async Task WriteOutputAsync(string path, byte[] content, bool privateFile = false, bool overwrite = true)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)!;
        var temporary = Path.Combine(directory, ".einvoice-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                BufferSize = 65536, Options = FileOptions.Asynchronous | FileOptions.WriteThrough };
            if (privateFile && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temporary, options))
            {
                await stream.WriteAsync(content);
                await stream.FlushAsync();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
