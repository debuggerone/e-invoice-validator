// Checks that delivery receipts are authenticated, positive and correlated to the message.

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class As4ReceiptValidationTests
{
    private sealed class StubVerifier(As4ReceiptResult result) : IAs4ReceiptVerifier
    {
        public Task<As4ReceiptResult> VerifyAsync(ReadOnlyMemory<byte> receipt,
            CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    [Fact]
    public async Task AcceptsVerifiedCorrelatedReceipt()
    {
        var result = await As4ReceiptValidation.ValidateAsync(
            new StubVerifier(new As4ReceiptResult("m1", true, null, "verified")),
            Encoding.UTF8.GetBytes("<receipt/>"), "m1");
        Assert.True(result.Accepted);
    }

    [Fact]
    public async Task RejectsWrongMessageId()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            As4ReceiptValidation.ValidateAsync(
                new StubVerifier(new As4ReceiptResult("wrong", true, null, "verified")),
                Encoding.UTF8.GetBytes("<receipt/>"), "m1"));
    }

    [Fact]
    public async Task RejectsNegativeReceipt()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            As4ReceiptValidation.ValidateAsync(
                new StubVerifier(new As4ReceiptResult("m1", false, "EBMS:0004", null)),
                Encoding.UTF8.GetBytes("<receipt/>"), "m1"));
    }

    [Fact]
    public async Task RejectsMissingVerifiedEvidence()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            As4ReceiptValidation.ValidateAsync(
                new StubVerifier(new As4ReceiptResult("m1", true, null, null)),
                Encoding.UTF8.GetBytes("<receipt/>"), "m1"));
    }
}
