using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchReportingExternalFactsCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string report = """<Report><ReportDocument><IssueDateTime><DateTimeString>20261210123000</DateTimeString></IssueDateTime><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender></ReportDocument><TransactionsReport><Invoice/><Transactions><CategoryCode>TMA1</CategoryCode><TransactionsCurrency>EUR</TransactionsCurrency><TaxExclusiveAmount>100</TaxExclusiveAmount><TaxSubtotal><TaxPercent>20</TaxPercent><TaxableAmount>70</TaxableAmount></TaxSubtotal><TaxSubtotal><TaxPercent>10</TaxPercent><TaxableAmount>30</TaxableAmount></TaxSubtotal></Transactions></TransactionsReport></Report>""";
        var xml = Encoding.UTF8.GetBytes(report);
        var hash = Convert.ToHexString(SHA256.HashData(xml));
        var group = new FrenchReportingMarginGroup("EUR", "100.00", [new("20.0", "70.00"), new("10", "30")]);
        var evidence = new FrenchReportingMarginEvidence(hash, new Dictionary<int, FrenchReportingMarginGroup> { [1] = group });
        var valid = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence);
        var noEvidence = FrenchTransactionReporting15Validator.CheckMargin(xml, null);
        var stale = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence with { InputSha256 = new string('0', 64) });
        var wrong = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence with { ByGroup = new Dictionary<int, FrenchReportingMarginGroup> { [1] = group with { TotalTaxableMargin = "101", Rates = [new("20", "70"), new("10", "29")] } } });
        var ambiguous = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence with { ByGroup = new Dictionary<int, FrenchReportingMarginGroup> { [1] = group with { TotalTaxableMargin = "101", Rates = [new("20", "70"), new("20.0", "70"), new("10", "29")] } } });
        check(valid.Complete && valid.Issues.Count == 0 && !noEvidence.Complete && !stale.Complete && !stale.Issues.Any(i => i.Severity == "error"),
            "Margin checks require authenticated facts for the exact TMA1 group and rate");
        check(wrong.Complete && wrong.Issues.Count(i => i.Rule == "FR-PPF-G1-57" && i.Severity == "error") == 2 &&
            !ambiguous.Complete && ambiguous.Issues.Count(i => i.Rule == "FR-PPF-G1-57" && i.Severity == "error") == 2,
            "Ambiguous margin evidence does not hide independent total and rate discrepancies");
        var otherCurrency = evidence with { ByGroup = new Dictionary<int, FrenchReportingMarginGroup> { [1] = group with { CurrencyCode = "USD" } } };
        var wrongCurrency = FrenchTransactionReporting15Validator.CheckMargin(xml, otherCurrency);
        var wrongIndex = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence with { ByGroup = new Dictionary<int, FrenchReportingMarginGroup> { [0] = group } });
        var duplicateRateXml = Encoding.UTF8.GetBytes(report.Replace("<TaxPercent>10</TaxPercent>", "<TaxPercent>20.00</TaxPercent>"));
        var duplicateRateFacts = evidence with { InputSha256 = Convert.ToHexString(SHA256.HashData(duplicateRateXml)) };
        check(!wrongCurrency.Complete && !wrongCurrency.Issues.Any(i => i.Severity == "error") && !wrongIndex.Complete &&
            !FrenchTransactionReporting15Validator.CheckMargin(duplicateRateXml, duplicateRateFacts).Complete,
            "Margin checks do not infer currencies, group positions or duplicate rate allocation");

        var registration = new FrenchReportingRegistrationEvidence(hash, new Dictionary<int, FrenchReportingRegistrationContext>
        {
            [0] = new(new(false, null), new(false, null)),
            [1] = new(new(true, false), new(false, null), true, "123456789"),
            [2] = new(null, null)
        });
        var registrationResult = FrenchTransactionReporting15Validator.CheckRegistration(xml, registration);
        var staleRegistration = FrenchTransactionReporting15Validator.CheckRegistration(xml, registration with { InputSha256 = new string('0', 64) });
        check(!registrationResult.Complete && registrationResult.Issues.Any(i => i.Rule == "FR-PPF-G1-69" && i.Severity == "error") &&
            !staleRegistration.Complete && !staleRegistration.Issues.Any(i => i.Severity == "error"),
            "Unrelated and unused registration facts do not hide a bound B2C seller violation; stale facts cannot establish it");

        var creation = new FrenchReportingCreationEvidence(hash, "20261210123000", "0238", "1234", true, true);
        var creationGood = FrenchReporting15Creation.Check(xml, creation);
        var creationBad = FrenchReporting15Creation.Check(xml, creation with { GeneratedAtCreation = false });
        var creationUnknown = FrenchReporting15Creation.Check(xml, creation with { GeneratedAtCreation = null });
        var creationUnbound = FrenchReporting15Creation.Check(xml, creation with { SenderId = "9999" });
        check(creationGood.Complete && creationGood.Issues.Count == 0 &&
            creationBad.Issues.Any(i => i.Rule == "FR-PPF-G7-40" && i.Severity == "error") &&
            !creationUnknown.Complete && !creationUnbound.Complete,
            "Report creation checks bind the timestamp, sender and independently authenticated platform facts");
        var publicXml = Encoding.UTF8.GetBytes(report.Replace("<RoleCode>WK</RoleCode>", "<RoleCode>DFH</RoleCode>"));
        var publicFacts = creation with { InputSha256 = Convert.ToHexString(SHA256.HashData(publicXml)), GeneratedByPublicPlatform = true, MatchesProcessingTimestamp = true };
        var publicGood = FrenchReporting15Creation.Check(publicXml, publicFacts);
        var publicConflict = FrenchReporting15Creation.Check(publicXml, publicFacts with { GeneratedAtCreation = false });
        var publicBad = FrenchReporting15Creation.Check(publicXml, publicFacts with { GeneratedAtCreation = false, MatchesProcessingTimestamp = false });
        check(publicGood.Complete && !publicConflict.Complete && !publicConflict.Issues.Any(i => i.Severity == "error") &&
            publicBad.Issues.Any(i => i.Rule == "FR-PPF-G7-40" && i.Severity == "error"),
            "Public-platform creation remains incomplete when the source interpretations disagree");
    }
}
