// Loads inbound recipient routing policy from a file.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>
/// Durable explicit allowlist of participant and document/process combinations.
/// The application must protect the directory from untrusted writes and provide
/// cross-host distribution or transactional storage when required.
/// </summary>
public sealed class FileInboundRoutingPolicy : IInboundRoutingPolicy
{
    private sealed record Entry(string ParticipantScheme, string ParticipantValue, string DocumentScheme,
        string DocumentType, string ProcessScheme, string Process);
    private readonly string _directory;

    public FileInboundRoutingPolicy(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Grants a particular recipient capability. Existing grants are retained.</summary>
    public void Grant(Participant participant, Capability capability)
    {
        var entry = Build(participant, capability);
        var path = PathFor(entry);
        var temp = Path.Combine(_directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, entry);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                if (!ReadMatch(path, entry))
                    throw new InvalidDataException("Routing entry mismatch.");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public Task<bool> IsServicedAsync(Participant recipient, Capability capability, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entry = Build(recipient, capability);
        var path = PathFor(entry);
        try
        {
            return Task.FromResult(ReadMatch(path, entry));
        }
        catch (FileNotFoundException) { return Task.FromResult(false); }
    }

    /// <summary>Removes a grant; already authorised in-flight processing may complete.</summary>
    public void Revoke(Participant recipient, Capability capability)
    {
        var entry = Build(recipient, capability);
        var path = PathFor(entry);
        try
        {
            if (!ReadMatch(path, entry))
                throw new InvalidDataException("Routing entry mismatch.");
            File.Delete(path);
        }
        catch (FileNotFoundException) { }
    }

    private static Entry Build(Participant participant, Capability capability)
    {
        _ = PeppolIdentifiers.ParticipantId(participant);
        _ = PeppolIdentifiers.DocumentTypeId(capability);
        _ = PeppolIdentifiers.ProcessId(capability);
        return new Entry(participant.Scheme.ToLowerInvariant(), participant.Value.ToLowerInvariant(),
            capability.DocumentTypeScheme, capability.DocumentType, capability.ProcessScheme, capability.Process);
    }
    private string PathFor(Entry entry)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entry);
        return Path.Combine(_directory, Convert.ToHexString(SHA256.HashData(bytes)) + ".json");
    }
    private static bool ReadMatch(string path, Entry expected)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 128 * 1024)
            throw new InvalidDataException("Routing entry too large.");
        var actual = JsonSerializer.Deserialize<Entry>(stream) ?? throw new InvalidDataException("Invalid routing entry.");
        return actual == expected;
    }
}
