// Checks authenticated hybrid negotiation and rejection of missing or mismatched capabilities.

using System;
using System.Security.Cryptography;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4HybridNegotiationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    private static As4HybridNegotiation.Capability Cap(bool required = false,
        bool authenticated = true, string suite = "hybrid-v1", string recipient = "participant-1") =>
        new(recipient, "v1", suite, Now.AddMinutes(5), required, authenticated);

    [Fact]
    public void ClassicalOnlyWhenNoCapabilityIsAdvertised() =>
        Assert.False(As4HybridNegotiation.Select(null, null, "participant-1", Now).Hybrid);

    [Fact]
    public void SelectsAuthenticatedMatchingHybridSuite()
    {
        var result = As4HybridNegotiation.Select(Cap(), Cap(), "participant-1", Now);
        Assert.True(result.Hybrid);
        Assert.Equal("hybrid-v1", result.Suite);
    }

    [Fact]
    public void RejectsUnauthenticatedPeer() =>
        Assert.Throws<CryptographicException>(() =>
            As4HybridNegotiation.Select(Cap(), Cap(authenticated: false), "participant-1", Now));

    [Fact]
    public void RejectsRequiredSuiteMismatch() =>
        Assert.Throws<CryptographicException>(() =>
            As4HybridNegotiation.Select(Cap(required: true), Cap(suite: "other"),
                "participant-1", Now));

    [Fact]
    public void RejectsMissingRequiredPeer() =>
        Assert.Throws<CryptographicException>(() =>
            As4HybridNegotiation.Select(Cap(required: true), null, "participant-1", Now));

    [Fact]
    public void RejectsExpiredOrWrongRecipient() =>
        Assert.Throws<CryptographicException>(() =>
            As4HybridNegotiation.Select(Cap(), Cap(recipient: "other"), "participant-1", Now));
}
