namespace Peppol.Client;

public sealed record As4RemoteError(string RefToMessageId, string ErrorCode, string? Detail);

/// <summary>Authenticates and extracts one AS4 error signal.</summary>
public interface IAs4ErrorVerifier
{
    Task<As4RemoteError> VerifyErrorAsync(ReadOnlyMemory<byte> signal, CancellationToken cancellationToken = default);
}

/// <summary>A verified, correlated failure signal received from the remote access point.</summary>
public sealed class As4RemoteErrorException : Exception
{
    public As4RemoteError Error { get; }
    public As4RemoteErrorException(As4RemoteError error) : base("The remote access point rejected the message: " + error.ErrorCode) => Error = error;
}
