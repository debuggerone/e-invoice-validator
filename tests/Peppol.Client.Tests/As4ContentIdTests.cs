using System;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4ContentIdTests
{
    [Theory]
    [InlineData("payload@example.org", "payload@example.org")]
    [InlineData("<payload@example.org>", "payload@example.org")]
    [InlineData("  <payload@example.org>  ", "payload@example.org")]
    public void NormalizesContentId(string input, string expected) =>
        Assert.Equal(expected, As4ContentId.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("payload")]
    [InlineData("@example.org")]
    [InlineData("payload@")]
    [InlineData("payload@@example.org")]
    [InlineData("payload@example.org\r\nInjected: yes")]
    [InlineData("\r\npayload@example.org")]
    [InlineData("payload@example.org\n")]
    [InlineData("payload@example.org\r")]
    [InlineData("<payload@example.org")]
    [InlineData("payload@example.org>")]
    [InlineData("payload @example.org")]
    [InlineData(".payload@example.org")]
    [InlineData("payload.@example.org")]
    [InlineData("pay..load@example.org")]
    [InlineData("payload@.example.org")]
    [InlineData("payload@example.org.")]
    [InlineData("payload@example..org")]
    [InlineData("payload!tag@example.org")]
    [InlineData("payload/example@example.org")]
    [InlineData("payload@example:org")]
    [InlineData("payload@example[org]")]
    public void RejectsMalformedContentId(string input) =>
        Assert.Throws<ArgumentException>(() => As4ContentId.Normalize(input));

    [Fact]
    public void RejectsDuplicateIdsAcrossBracketedAndBareForms() =>
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4ContentId.EnsureUnique(new[] { "<payload@example.org>", "payload@example.org" }));

    [Fact]
    public void AcceptsDistinctIds() =>
        As4ContentId.EnsureUnique(new[] { "one@example.org", "two@example.org" });
}
