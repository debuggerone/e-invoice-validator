// Checks Content-ID normalization, limits and duplicate attachment rejection.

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
    [InlineData("-payload@example.org")]
    [InlineData("payload-@example.org")]
    [InlineData("+payload@example.org")]
    [InlineData("payload+@example.org")]
    [InlineData("payload@-example.org")]
    [InlineData("payload@example-.org")]
    [InlineData("payload@exam_ple.org")]
    [InlineData("payload@example+org")]
    public void RejectsMalformedContentId(string input) =>
        Assert.Throws<ArgumentException>(() => As4ContentId.Normalize(input));

    [Fact]
    public void AcceptsMaximumSupportedLocalPartAndDomainLabel()
    {
        var local = new string('a', 64);
        var label = new string('b', 63);
        Assert.Equal(local + "@" + label + ".org",
            As4ContentId.Normalize(local + "@" + label + ".org"));
    }

    [Fact]
    public void RejectsOverlongAddressComponents()
    {
        Assert.Throws<ArgumentException>(() =>
            As4ContentId.Normalize(new string('a', 65) + "@example.org"));
        Assert.Throws<ArgumentException>(() =>
            As4ContentId.Normalize("payload@" + new string('a', 64) + ".org"));
    }

    [Fact]
    public void RejectsDuplicateIdsAcrossBracketedAndBareForms() =>
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4ContentId.EnsureUnique(new[] { "<payload@example.org>", "payload@example.org" }));

    [Fact]
    public void AcceptsDistinctIds() =>
        As4ContentId.EnsureUnique(new[] { "one@example.org", "two@example.org" });
    [Fact]
    public void HeaderAndCidReferenceRoundTrip()
    {
        Assert.Equal("<payload@example.org>", As4ContentId.ToHeaderValue("payload@example.org"));
        var uri = As4ContentId.ToCidUri("<payload@example.org>");
        Assert.Equal("payload@example.org", As4ContentId.FromCidUri(uri));
        Assert.Equal("payload@example.org", As4ContentId.ResolveReference(uri,
            new[] { "<payload@example.org>", "other@example.org" }));
    }

    [Theory]
    [InlineData("cid:payload%")]
    [InlineData("cid:payload%ZZ@example.org")]
    [InlineData("cid:payload%2540example.org")]
    [InlineData("cid:payload@example.org")]
    public void RejectsNonCanonicalCidUris(string uri) =>
        Assert.Throws<ArgumentException>(() => As4ContentId.FromCidUri(uri));

    [Theory]
    [InlineData("< payload@example.org>")]
    [InlineData("<payload@example.org >")]
    public void RejectsBracketedWhitespace(string value) =>
        Assert.Throws<ArgumentException>(() => As4ContentId.Normalize(value));

    [Fact]
    public void RejectsDuplicateUnrelatedAttachmentsDuringResolution()
    {
        var uri = As4ContentId.ToCidUri("payload@example.org");
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4ContentId.ResolveReference(uri, new[]
            {
                "payload@example.org", "other@example.org", "<other@example.org>"
            }));
    }

    [Fact]
    public void RejectsUnresolvedOrAmbiguousAttachmentReference()
    {
        var uri = As4ContentId.ToCidUri("payload@example.org");
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4ContentId.ResolveReference(uri, new[] { "other@example.org" }));
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            As4ContentId.ResolveReference(uri,
                new[] { "payload@example.org", "<payload@example.org>" }));
    }
}

