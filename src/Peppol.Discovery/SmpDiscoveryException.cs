// Defines failure categories for SMP discovery.

using System.Net;

namespace Peppol.Discovery;

public enum SmpDiscoveryFailure
{
    NotFound, Unauthorized, Forbidden, RateLimited, ServerFailure, RedirectForbidden, UnexpectedStatus
}

/// <summary>HTTP-level SMP lookup failure; no retry or fallback is implied.</summary>
public sealed class SmpDiscoveryException : Exception
{
    public SmpDiscoveryFailure Failure
    {
        get;
    }
    public HttpStatusCode StatusCode
    {
        get;
    }
    public TimeSpan? RetryAfter
    {
        get;
    }

    public SmpDiscoveryException(SmpDiscoveryFailure failure, HttpStatusCode statusCode, TimeSpan? retryAfter = null)
        : base("SMP metadata request failed: " + failure)
    {
        Failure = failure;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }
}
