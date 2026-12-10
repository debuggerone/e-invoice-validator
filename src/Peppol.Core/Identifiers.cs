// Builds and validates Peppol participant and document identifiers.

using System.Security.Cryptography;
using System.Text;

namespace Peppol.Core;

public static class PeppolIdentifiers
{
    public static string ParticipantId(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        RequireScheme(participant.Scheme, nameof(participant.Scheme));
        Require(participant.Value, nameof(participant.Value));
        return participant.Scheme + "::" + participant.Value;
    }

    public static string DocumentTypeId(Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        RequireScheme(capability.DocumentTypeScheme, nameof(capability.DocumentTypeScheme));
        Require(capability.DocumentType, nameof(capability.DocumentType));
        return capability.DocumentTypeScheme + "::" + capability.DocumentType;
    }

    public static string ProcessId(Capability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        RequireScheme(capability.ProcessScheme, nameof(capability.ProcessScheme));
        Require(capability.Process, nameof(capability.Process));
        return capability.ProcessScheme + "::" + capability.Process;
    }

    /// <summary>Returns the SHA-256/Base32 participant label used by the Peppol SML DNS lookup.</summary>
    public static string SmlParticipantLabel(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ValidateDnsLabel(participant.Scheme, nameof(participant.Scheme));
        Require(participant.Value, nameof(participant.Value));
        return Base32(SHA256.HashData(Encoding.UTF8.GetBytes(participant.Value.ToLowerInvariant())));
    }

    public static void ValidateDnsLabel(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 63 || value[0] == '-' || value[^1] == '-' ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("Value must be a valid ASCII DNS label.", parameterName);
    }

    private static string Base32(ReadOnlySpan<byte> bytes)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new StringBuilder((bytes.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                output.Append(alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0)
            output.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return output.ToString();
    }

    private static void Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            throw new ArgumentException("Identifier component is missing or malformed.", name);
    }

    private static void RequireScheme(string value, string name)
    {
        Require(value, name);
        if (value.Contains("::", StringComparison.Ordinal))
            throw new ArgumentException("Identifier scheme is malformed.", name);
    }
}
