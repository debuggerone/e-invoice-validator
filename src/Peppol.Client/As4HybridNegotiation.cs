// Handles negotiation of hybrid cryptography for AS4 messages.

using System;
using System.Security.Cryptography;

namespace Peppol.Client;

/// <summary>
/// Local fail-closed capability selection for an optional, non-Peppol-standard
/// hybrid extension. Peer authentication and transcript binding are required
/// separately; this class does not authenticate capability advertisements.
/// </summary>
public static class As4HybridNegotiation
{
    public sealed record Capability(string Recipient, string Version,
        string Suite, DateTimeOffset ExpiresAt, bool Required, bool Authenticated);

    public sealed record Selection(bool Hybrid, string? Suite);

    public static Selection Select(Capability? local, Capability? peer,
        string expectedRecipient, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedRecipient);
        if (local is null)
        {
            if (peer is not null)
            {
                Validate(peer, expectedRecipient, now, requireAuthentication: true);
                if (peer.Required)
                    throw new CryptographicException("Peer requires unsupported hybrid security");
            }
            return new Selection(false, null);
        }
        Validate(local, expectedRecipient, now, requireAuthentication: false);
        if (peer is null)
        {
            if (local.Required)
                throw new CryptographicException("Required hybrid capability missing");
            return new Selection(false, null);
        }
        Validate(peer, expectedRecipient, now, requireAuthentication: true);
        if (local.Version != peer.Version || local.Suite != peer.Suite)
        {
            if (local.Required || peer.Required)
                throw new CryptographicException("Hybrid suite mismatch; downgrade forbidden");
            return new Selection(false, null);
        }
        return new Selection(true, local.Suite);
    }

    private static void Validate(Capability capability, string recipient,
        DateTimeOffset now, bool requireAuthentication)
    {
        if (!string.Equals(capability.Recipient, recipient, StringComparison.Ordinal) ||
            capability.ExpiresAt <= now ||
            string.IsNullOrWhiteSpace(capability.Version) ||
            string.IsNullOrWhiteSpace(capability.Suite) ||
            (requireAuthentication && !capability.Authenticated))
            throw new CryptographicException("Invalid or unauthenticated hybrid capability");
    }
}
