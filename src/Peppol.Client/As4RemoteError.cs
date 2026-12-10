// Represents errors and diagnostics returned by a remote AS4 endpoint.

namespace Peppol.Client;

public sealed record As4ErrorDiagnostic(string Code, string Severity, string? Detail);
public sealed record As4RemoteError(string RefToMessageId, string ErrorCode, string? Detail)
{
    public IReadOnlyList<As4ErrorDiagnostic> Diagnostics { get; init; } = Array.Empty<As4ErrorDiagnostic>();
}

/// <summary>Authenticates and extracts one AS4 error signal.</summary>
public interface IAs4ErrorVerifier
{
    Task<As4RemoteError> VerifyErrorAsync(ReadOnlyMemory<byte> signal, CancellationToken cancellationToken = default);
}

/// <summary>A verified, correlated failure signal received from the remote access point.</summary>
public sealed class As4RemoteErrorException : Exception
{
    public As4RemoteError Error
    {
        get;
    }
    public As4RemoteErrorException(As4RemoteError error) : base("The remote access point rejected the message: " + error.ErrorCode) => Error = error;
}
