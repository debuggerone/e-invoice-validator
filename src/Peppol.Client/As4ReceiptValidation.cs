// Defines AS4 receipt validation results and verifier contracts.

using System.Collections.Concurrent;

namespace Peppol.Client;

/// <summary>Transport-neutral AS4 receipt outcome. The XML signature and
/// receipt evidence MUST be verified by a separate trusted verifier.</summary>
public sealed record As4ReceiptResult(
    string RefToMessageId, bool Accepted, string? ErrorCode, string? Evidence);

public interface IAs4ReceiptVerifier
{
    Task<As4ReceiptResult> VerifyAsync(
        ReadOnlyMemory<byte> receipt, CancellationToken cancellationToken = default);
}

/// <summary>Ensures receipts are authenticated, correlated and successful.
/// Never treats an unverified SOAP response as delivery evidence.</summary>
public static class As4ReceiptValidation
{
    public static async Task<As4ReceiptResult> ValidateAsync(
        IAs4ReceiptVerifier verifier, ReadOnlyMemory<byte> receipt,
        string expectedMessageId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(verifier);
        if (string.IsNullOrWhiteSpace(expectedMessageId))
            throw new ArgumentException("Expected message ID required", nameof(expectedMessageId));
        if (receipt.IsEmpty)
            throw new ArgumentException("Receipt is empty", nameof(receipt));
        var result = await verifier.VerifyAsync(receipt, cancellationToken).ConfigureAwait(false);
        if (result is null || !string.Equals(result.RefToMessageId, expectedMessageId, StringComparison.Ordinal))
            throw new InvalidOperationException("AS4 receipt message ID mismatch");
        if (!result.Accepted || !string.IsNullOrEmpty(result.ErrorCode))
            throw new InvalidOperationException("AS4 receipt indicates a delivery error: " + result.ErrorCode);
        if (string.IsNullOrWhiteSpace(result.Evidence))
            throw new InvalidOperationException("AS4 receipt has no verified evidence");
        return result;
    }
}
