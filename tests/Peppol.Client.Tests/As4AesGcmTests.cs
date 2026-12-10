// Checks authenticated encryption, tamper rejection and required hybrid negotiation.

using System;
using System.Security.Cryptography;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4AesGcmTests
{
    [Fact]
    public void RoundTripWithAuthenticatedMetadata()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] message = { 1, 2, 3, 4, 5 };
        byte[] aad = { 10, 20, 30 };
        byte[] encrypted = As4AesGcm.Encrypt(message, key, aad);
        Assert.NotEqual(message, encrypted);
        Assert.Equal(message, As4AesGcm.Decrypt(encrypted, key, aad));
    }

    [Fact]
    public void TamperingAndWrongMetadataAreRejected()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] encrypted = As4AesGcm.Encrypt(new byte[] { 7, 8 }, key, new byte[] { 1 });
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            As4AesGcm.Decrypt(encrypted, key, new byte[] { 2 }));
        encrypted[^1] ^= 1;
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            As4AesGcm.Decrypt(encrypted, key, new byte[] { 1 }));
    }

    [Fact]
    public void RequiredHybridModeDoesNotDowngrade()
    {
        var policy = new As4SecurityPolicy(
            AllowHybridPostQuantum: true, PeerSupportsHybridPostQuantum: false,
            RequireHybridPostQuantum: true);
        Assert.Throws<InvalidOperationException>(() => policy.SelectMode());
    }
}
