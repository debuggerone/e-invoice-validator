// Checks SML NAPTR profile resolution and rejects unsupported records.

using Peppol.Discovery;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class NaptrSmlProfileTests
{
    private sealed class Lookup(string expression) : INaptrLookup
    {
        public Task<IReadOnlyList<NaptrRecord>> QueryAsync(string dnsName, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NaptrRecord>>([new(100, 10, "u", "MeTa:SmP", expression, ".")]);
    }

    [Fact]
    public async Task ResolvesStandardConstantAndPreservesPathCase()
    {
        var resolver = new NaptrSmlResolver(new Lookup("!.*!https://smp.example.org/Metadata!"));
        Assert.Equal("https://smp.example.org/Metadata", (await resolver.ResolveSmpAsync("participant.example", default)).AbsoluteUri);
    }

    [Theory]
    [InlineData("!^.*$!https://smp.example.org/!")]
    [InlineData("!.*!https://smp.example.org/?!")]
    [InlineData("!.*!https://user@smp.example.org/!")]
    [InlineData("!.*!http://smp.example.org/!")]
    public async Task RejectsNonProfileRecords(string expression)
    {
        var resolver = new NaptrSmlResolver(new Lookup(expression));
        await Assert.ThrowsAsync<InvalidDataException>(() => resolver.ResolveSmpAsync("participant.example", default));
    }
}
