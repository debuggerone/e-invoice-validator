// Identifies published French public-platform status codes without inferring transitions.

namespace EInvoice.SDK.France;

/// <summary>Object of a status in the French public-platform v3.2 exchange specification.</summary>
public enum FrenchStatusSubject
{
    Invoice,
    MandatoryInvoiceData,
    EReportingIn,
    EReportingRe,
    DirectoryData,
    LifecycleMessage,
    TransportFlow
}

/// <summary>A status code is meaningful only together with its subject and source version.</summary>
public sealed record FrenchLifecycleStatus(FrenchStatusSubject Subject, string Code, string Label, string SourceVersion);

/// <summary>
/// French public-platform status codes from the v3.2 lifecycle annex. This is a code lookup,
/// not a CDAR parser, state machine, legal compliance check or platform connectivity implementation.
/// </summary>
public static class FrenchLifecycleStatusCatalog
{
    private static readonly IReadOnlyDictionary<(FrenchStatusSubject Subject, string Code), string> Labels =
        new Dictionary<(FrenchStatusSubject, string), string>
        {
            [(FrenchStatusSubject.Invoice, "200")] = "Déposée",
            [(FrenchStatusSubject.Invoice, "210")] = "Refusée",
            [(FrenchStatusSubject.Invoice, "212")] = "Encaissée",
            [(FrenchStatusSubject.Invoice, "213")] = "Rejetée",
            [(FrenchStatusSubject.MandatoryInvoiceData, "250")] = "Déposée",
            [(FrenchStatusSubject.MandatoryInvoiceData, "251")] = "Rejetée",
            [(FrenchStatusSubject.EReportingIn, "300")] = "Déposée",
            [(FrenchStatusSubject.EReportingIn, "301")] = "Rejetée",
            [(FrenchStatusSubject.EReportingRe, "300")] = "Déposée",
            [(FrenchStatusSubject.EReportingRe, "301")] = "Rejetée",
            [(FrenchStatusSubject.DirectoryData, "400")] = "Acceptée",
            [(FrenchStatusSubject.DirectoryData, "401")] = "Rejetée",
            [(FrenchStatusSubject.LifecycleMessage, "601")] = "Rejeté",
            [(FrenchStatusSubject.TransportFlow, "500")] = "Recevable",
            [(FrenchStatusSubject.TransportFlow, "501")] = "Irrecevable"
        };

    public static bool TryResolve(FrenchStatusSubject subject, string code, out FrenchLifecycleStatus? status)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (Labels.TryGetValue((subject, code), out var label))
        {
            status = new(subject, code, label, "DGFiP-3.2 / CDV annex 2.3");
            return true;
        }
        status = null;
        return false;
    }
}
