// Defines codes used in Peppol invoice responses.

namespace Peppol.Client;

/// <summary>OpenPeppol T111 clarification lists pinned in peppol-response-sources.lock.json.</summary>
internal static class PeppolInvoiceResponseCodes
{
    private static readonly HashSet<string> Reasons = new("NON REF LEG REC QUA DEL PRI QTY ITM PAY UNR FIN PPD OTH".Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> Actions = new("NOA PIN NIN CNF CNP CNA OTH".Split(' '), StringComparer.Ordinal);
    public static bool IsValid(string? list, string? code) => list switch
    {
        "OPStatusReason" => code is not null && Reasons.Contains(code),
        "OPStatusAction" => code is not null && Actions.Contains(code),
        _ => false
    };
}
