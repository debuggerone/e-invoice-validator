// Handles document data used in Peppol reporting.

using Peppol.Core;

namespace Peppol.Client;

internal static class PeppolReportingDocument
{
    public static bool IsStatistics(Message message) =>
        message.Capability.DocumentType.StartsWith("urn:fdc:peppol:transaction-statistics-report:", StringComparison.Ordinal) ||
        message.Capability.DocumentType.StartsWith("urn:fdc:peppol:end-user-statistics-report:", StringComparison.Ordinal);
}
