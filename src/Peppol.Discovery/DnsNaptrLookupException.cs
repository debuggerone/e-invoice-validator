// Defines failure categories for DNS NAPTR lookup.

namespace Peppol.Discovery;

public enum DnsNaptrFailure
{
    NameNotFound, ServerFailure, Refused, Truncated, Unauthenticated, UnexpectedResponse
}

/// <summary>DNS lookup failure; callers decide whether and when to retry.</summary>
public sealed class DnsNaptrLookupException : Exception
{
    public DnsNaptrFailure Failure
    {
        get;
    }
    public DnsNaptrLookupException(DnsNaptrFailure failure) : base("SML DNS lookup failed: " + failure) => Failure = failure;
}
