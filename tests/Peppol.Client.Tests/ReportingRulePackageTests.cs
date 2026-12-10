// Checks monthly reports against the pinned reporting rules.

using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class ReportingRulePackageTests
{
    [Fact]
    public void EmptyMonthlyReportsConformToPinnedReportingRules()
    {
        var directory = Environment.GetEnvironmentVariable("PEPPOL_REPORT_RULE_PACKAGE");
        if (string.IsNullOrEmpty(directory))
            return;
        var rules = new PeppolReportingRules(directory);
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 1, 31);
        var tsr = TransactionStatisticsReport.Create("PDE123456", start, end, Array.Empty<AcknowledgedPeppolTransaction>());
        var eusr = EndUserStatisticsReport.Create("PDE123456", start, end, Array.Empty<PeppolEndUserActivity>());
        var tsrResult = rules.ValidateTransaction(tsr);
        var eusrResult = rules.ValidateEndUser(eusr);
        Assert.True(tsrResult.IsValid, string.Join("; ", tsrResult.Issues.Select(x => x.Rule + ": " + x.Message)));
        Assert.True(eusrResult.IsValid, string.Join("; ", eusrResult.Issues.Select(x => x.Rule + ": " + x.Message)));
    }
}
