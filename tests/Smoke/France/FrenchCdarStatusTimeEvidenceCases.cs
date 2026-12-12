using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchCdarStatusTimeEvidenceCases
{
    internal static void Run(Action<bool, string> check)
    {
        FrenchCdarTransitionCases.Run(check);
        const string source = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:AcknowledgementDocument><a:IssueDateTime><u:DateTimeString format="204">20260701120000</u:DateTimeString></a:IssueDateTime></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var xml = Encoding.UTF8.GetBytes(source);
        var facts = new FrenchCdarStatusTime15Evidence(Convert.ToHexString(SHA256.HashData(xml)), "20260701120000", true, true, true);
        var good = FrenchCdar15StatusTimeEvidence.Check(xml, facts);
        var conflict = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { UsesCet = false });
        var bad = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { UsesCet = false, UsesParisTime = false });
        var missing = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { UsesCet = false, UsesParisTime = null });
        var stale = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { InputSha256 = new string('0', 64) });
        check(good.Complete && good.Issues.Count == 0 && !conflict.Complete && !conflict.Issues.Any(i => i.Severity == "error") &&
            bad.Complete && bad.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") && !missing.Complete && !stale.Complete,
            "Status time evidence preserves CET and Paris ambiguity and binds to the message");
        var nonPlatformGood = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = false, UsesParisTime = null });
        var nonPlatformBad = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = false, UsesCet = false, UsesParisTime = null });
        var badTimestamp = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { StatusTimestamp = "20260701120001" });
        var duplicate = Encoding.UTF8.GetBytes(source.Replace("</r:AcknowledgementDocument>", "<a:IssueDateTime><u:DateTimeString format=\"204\">20260701120000</u:DateTimeString></a:IssueDateTime></r:AcknowledgementDocument>"));
        var publicXml = Encoding.UTF8.GetBytes(source.Replace("<r:AcknowledgementDocument>", "<r:ExchangedDocument><a:SenderTradeParty><a:GlobalID schemeID=\"0238\">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument>"));
        var contradictory = FrenchCdar15StatusTimeEvidence.Check(publicXml, facts with { InputSha256 = Convert.ToHexString(SHA256.HashData(publicXml)), IsPublicPlatformExchange = false });
        check(nonPlatformGood.Complete && nonPlatformBad.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") &&
            !badTimestamp.Complete && !contradictory.Complete && !FrenchCdar15StatusTimeEvidence.Check(duplicate, facts with { InputSha256 = Convert.ToHexString(SHA256.HashData(duplicate)) }).Complete,
            "Non-platform status timestamps use CET evidence and reject ambiguous or mismatched bindings");
        var extraAttribute = Encoding.UTF8.GetBytes(source.Replace("format=\"204\"", "format=\"204\" extra=\"unknown\""));
        var ambiguousTime = FrenchCdar15StatusTimeEvidence.Check(extraAttribute, facts with
        { InputSha256 = Convert.ToHexString(SHA256.HashData(extraAttribute)), UsesCet = false, UsesParisTime = false });
        check(!ambiguousTime.Complete && !ambiguousTime.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error"),
            "Unrecognized timestamp attributes prevent binding CDAR time-basis evidence");
        var unknownExchangeBad = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = null, UsesCet = false, UsesParisTime = false });
        var unknownExchangeGood = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = null });
        var unknownExchangeSplit = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = null, UsesCet = false });
        var unknownExchangeStale = FrenchCdar15StatusTimeEvidence.Check(xml, facts with { IsPublicPlatformExchange = null, UsesCet = false, UsesParisTime = false, InputSha256 = new string('0', 64) });
        var conflictBothFail = FrenchCdar15StatusTimeEvidence.Check(publicXml, facts with
            { InputSha256 = Convert.ToHexString(SHA256.HashData(publicXml)), IsPublicPlatformExchange = false, UsesCet = false, UsesParisTime = false });
        check(unknownExchangeBad.Complete && unknownExchangeBad.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") &&
            unknownExchangeGood.Complete && !unknownExchangeSplit.Complete && !unknownExchangeStale.Complete &&
            !unknownExchangeStale.Issues.Any(i => i.Severity == "error") && !conflictBothFail.Complete &&
            conflictBothFail.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error"),
            "Both interpretations can agree without exchange classification, but mismatched evidence cannot establish an outcome");
    }
}
