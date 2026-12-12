using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchExternalEvidenceCompositeCases
{
    internal static void Run(Action<bool, string> check, French15CompositeValidator cdarComposite, string cdar)
    {
        const string report = """<Report><ReportDocument><IssueDateTime><DateTimeString>20261210123000</DateTimeString></IssueDateTime><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender></ReportDocument><TransactionsReport><Transactions><CategoryCode>TMA1</CategoryCode><TransactionsCurrency>EUR</TransactionsCurrency><TaxExclusiveAmount>100</TaxExclusiveAmount><TaxSubtotal><TaxPercent>20</TaxPercent><TaxableAmount>100</TaxableAmount></TaxSubtotal></Transactions></TransactionsReport></Report>""";
        var xml = Encoding.UTF8.GetBytes(report);
        var hash = Convert.ToHexString(SHA256.HashData(xml));
        var creation = new FrenchReportingCreationEvidence(hash, "20261210123000", "0238", "1234", true, false);
        var margin = new FrenchReportingMarginEvidence(hash, new Dictionary<int, FrenchReportingMarginGroup> { [0] = new("EUR", "101", [new("20", "100")]) });
        var date = new DateOnly(2026, 12, 11);
        FrenchTransactionReporting15CompositeResult Transaction(FrenchReportingExternalEvidence? evidence) =>
            FrenchTransactionReporting15Composite.Check(xml, date, false, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, evidence);
        var transaction = Transaction(new(creation, margin));
        var stale = Transaction(new(creation with { InputSha256 = new string('0', 64) }, margin with { InputSha256 = new string('0', 64) }));
        check(transaction.Outcome == "rejected" && transaction.Issues.Any(i => i.Rule == "FR-PPF-G7-40" && i.Severity == "error") &&
            transaction.Issues.Any(i => i.Rule == "FR-PPF-G1-57" && i.Severity == "error") &&
            !stale.Issues.Any(i => i.Rule is "FR-PPF-G7-40" or "FR-PPF-G1-57" && i.Severity == "error"),
            "Transaction composite retains independent creation and margin findings and rejects stale facts");
        var paymentXml = Encoding.UTF8.GetBytes(report.Replace("<TransactionsReport>", "<PaymentsReport>").Replace("</TransactionsReport>", "</PaymentsReport>"));
        var paymentHash = Convert.ToHexString(SHA256.HashData(paymentXml));
        var paymentCreation = creation with { InputSha256 = paymentHash };
        var payment = FrenchPaymentReporting15Composite.Check(paymentXml, date, null, null, null, null, null, null, new(paymentCreation));
        var paymentStale = FrenchPaymentReporting15Composite.Check(paymentXml, date, null, null, null, null, null, null, new(creation));
        check(payment.Outcome == "rejected" && payment.Issues.Any(i => i.Rule == "FR-PPF-G7-40" && i.Severity == "error") &&
            !paymentStale.Issues.Any(i => i.Rule == "FR-PPF-G7-40" && i.Severity == "error"),
            "Payment composite applies creation facts only to the captured report");

        var cdarBytes = Encoding.UTF8.GetBytes(cdar);
        var cdarHash = Convert.ToHexString(SHA256.HashData(cdarBytes));
        var time = new FrenchCdarStatusTime15Evidence(cdarHash, "20261210123000", true, false, true);
        var paris = new Dictionary<string, bool> { ["message"] = true, ["status"] = true };
        French15CompositeResult Cdar(FrenchCdarStatusTime15Evidence? facts, bool? legacyCet, IReadOnlyDictionary<string, bool>? legacyParis = null) =>
            cdarComposite.CheckCdarWithStatusTime(cdarBytes, true, null, null, facts, timestampIsCet: legacyCet, parisTimestampEvidence: legacyParis);
        var conflictingTime = Cdar(time, null, paris);
        var failedTime = Cdar(time with { UsesParisTime = false }, null, new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        var staleTime = Cdar(time with { InputSha256 = new string('0', 64) }, false, new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        var legacyConflict = Cdar(null, false, paris);
        var legacyAgrees = Cdar(null, true, paris);
        var legacyFails = Cdar(null, false, new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        var independent = Cdar(time, null, new Dictionary<string, bool> { ["message"] = false, ["status"] = true });
        var competingEvidence = Cdar(time with { UsesCet = true }, false, paris);
        var wrongExchange = Cdar(time with { IsPublicPlatformExchange = false }, null, paris);
        var wrongExchangeBothFail = Cdar(time with { IsPublicPlatformExchange = false, UsesParisTime = false }, null,
            new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        var complementary = Cdar(time with { IsPublicPlatformExchange = null, UsesCet = null, UsesParisTime = null }, true, paris);
        var complementaryFailure = Cdar(time with { IsPublicPlatformExchange = null, UsesCet = null, UsesParisTime = null }, false,
            new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        bool TimeError(French15CompositeResult result) => result.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error");
        check(!TimeError(conflictingTime) && !TimeError(staleTime) && !TimeError(legacyConflict) && !TimeError(competingEvidence) && !TimeError(wrongExchange) &&
            conflictingTime.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information") &&
            !legacyAgrees.Issues.Any(i => i.Rule == "BR-FR-CDV-18") && TimeError(legacyFails) &&
            failedTime.Outcome == "rejected" && TimeError(failedTime),
            "CDAR reconciles authenticated and legacy status time interpretations without stale fallback");
        check(!complementary.Issues.Any(i => i.Rule == "BR-FR-CDV-18") && TimeError(complementaryFailure),
            "Bound status evidence combines complementary authenticated exchange and time-basis facts");
        check(TimeError(wrongExchangeBothFail) && wrongExchangeBothFail.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information"),
            "Conflicting exchange evidence preserves a violation established under both time interpretations");
        check(independent.Outcome == "rejected" && independent.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error" && i.Message.Contains("message", StringComparison.Ordinal)) &&
            !TimeError(independent), "CDAR preserves an independent message timestamp violation");
        var contradictedExchange = cdarComposite.CheckCdarWithStatusTime(cdarBytes, false, null, null, time with { IsPublicPlatformExchange = false },
            emittedByPublicPlatform: false, parisTimestampEvidence: new Dictionary<string, bool> { ["message"] = false, ["status"] = true });
        check(!TimeError(contradictedExchange) && contradictedExchange.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error" && i.Message.Contains("message", StringComparison.Ordinal)),
            "An identified public platform preserves independent timestamp checks despite conflicting exchange evidence");
        var otherXml = Encoding.UTF8.GetBytes(cdar.Replace("<a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode>",
            "<a:GlobalID schemeID=\"0238\">5678</a:GlobalID><a:RoleCode>WK</a:RoleCode>"));
        var otherTime = new FrenchCdarStatusTime15Evidence(Convert.ToHexString(SHA256.HashData(otherXml)), "20261210123000", false, false, null);
        var explicitOther = cdarComposite.CheckCdarWithStatusTime(otherXml, false, null, null, otherTime);
        var unknownOther = cdarComposite.CheckCdarWithStatusTime(otherXml, false, null, null, null, timestampIsCet: false);
        var legacyOther = cdarComposite.CheckCdarWithStatusTime(otherXml, false, null, null, null, timestampIsCet: false, emittedByPublicPlatform: false);
        var unknownOtherBoth = cdarComposite.CheckCdarWithStatusTime(otherXml, false, null, null, null, timestampIsCet: false,
            parisTimestampEvidence: new Dictionary<string, bool> { ["status"] = false });
        var boundUnknownOther = cdarComposite.CheckCdarWithStatusTime(otherXml, false, null, null,
            otherTime with { IsPublicPlatformExchange = null, UsesParisTime = false });
        check(TimeError(explicitOther) && !TimeError(unknownOther) && TimeError(legacyOther),
            "CDAR requires explicit non-platform context before relying on CET alone");
        check(TimeError(unknownOtherBoth) && TimeError(boundUnknownOther),
            "CDAR retains a time-basis error when both interpretations fail and exchange context is unknown");
        var malformed = Encoding.UTF8.GetBytes(cdar.Replace("20261210123000", "20261310123000"));
        var invalidSyntax = cdarComposite.CheckCdarWithStatusTime(malformed, true, null, null, time, parisTimestampEvidence: paris);
        check(invalidSyntax.Outcome == "rejected" && invalidSyntax.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error"),
            "CDAR retains timestamp syntax errors even when status evidence is stale");
        var duplicateStatus = Encoding.UTF8.GetBytes(cdar.Replace("</r:AcknowledgementDocument>", "<a:IssueDateTime><u:DateTimeString format=\"bad\">20261210123000</u:DateTimeString></a:IssueDateTime></r:AcknowledgementDocument>"));
        var duplicateWithContradiction = cdarComposite.CheckCdarWithStatusTime(duplicateStatus, false, null, null, null,
            emittedByPublicPlatform: false, parisTimestampEvidence: new Dictionary<string, bool> { ["message"] = false });
        check(duplicateWithContradiction.Issues.Any(i => i.Rule == "FR-PPF-G7-06" && i.Severity == "error" && i.Message.Contains("message", StringComparison.Ordinal)),
            "Ambiguous status data does not suppress independent identified-platform timestamp checks");

        var directory = Directory.CreateDirectory(Path.Combine("var", "tests", "status-schema-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            const string ns = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
            var xsd = Encoding.UTF8.GetBytes($"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{ns}\"><xs:element name=\"CrossDomainAcknowledgementAndResponse\" type=\"xs:anyType\"/></xs:schema>");
            File.WriteAllBytes(Path.Combine(directory, "schema.xsd"), xsd);
            var manifest = new RuleAssetManifest("fixture", "https://example.org/schema", "fixture", [new("schema.xsd", Convert.ToHexString(SHA256.HashData(xsd)))]);
            var definition = new FrenchSchemaPackageDefinition(manifest, "schema.xsd", "CrossDomainAcknowledgementAndResponse", ns, [], []) { DocumentIdentifiers = ["urn.cpro.gouv.fr:1p0:CDV:einvoicingF2"] };
            var descriptor = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(definition);
            var schema = FrenchExchangeSchemaValidator.Load(directory, descriptor, Convert.ToHexString(SHA256.HashData(descriptor)));
            var selected = cdarComposite.CheckCdarWithSchemaAndStatusTime(cdarBytes, true, schema, null, null, time, parisTimestampEvidence: paris);
            check(selected.SelectedSchemaChecked && !TimeError(selected) && selected.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "information"),
                "CDAR schema selection retains reconciled status time findings");
        }
        finally { Directory.Delete(directory, true); }
    }
}
