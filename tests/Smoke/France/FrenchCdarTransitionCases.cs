using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchCdarTransitionCases
{
    internal static void Run(Action<bool, string> check)
    {
        var reasonsJson = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012-cdar-reasons","version":"1.4","sourceArchiveSha256":"8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467","lists":{"status200":{"source":"https://example.org/reasons","values":["NON_TRANSMISE"],"complete":true},"status206":{"source":"https://example.org/reasons","values":["EXAMPLE"],"complete":false}}}""");
        var reasonHash = Convert.ToHexString(SHA256.HashData(reasonsJson));
        var reasons = FrenchCdar14ReasonLists.Load(reasonsJson, reasonHash);
        var rejectedHash = false;
        try { FrenchCdar14ReasonLists.Load(reasonsJson, new string('0', 64)); }
        catch (InvalidDataException) { rejectedHash = true; }
        check(reasons.HasList("status200") && reasons.Contains("status200", "NON_TRANSMISE") &&
            !reasons.Contains("status200", "UNKNOWN") && !reasons.HasList("status206") && rejectedHash,
            "CDAR reason checks use only complete lists authenticated by the supplied digest");
        var partiesXml = Encoding.UTF8.GetBytes("""<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:invoice</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:SenderTradeParty><a:RoleCode>SE</a:RoleCode></a:SenderTradeParty><a:RecipientTradeParty><a:RoleCode>BY</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:TypeCode>380</a:TypeCode><a:ProcessConditionCode>210</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""");
        var partyHash = Convert.ToHexString(SHA256.HashData(partiesXml));
        var partyPolicy = new FrenchCdarPartyPolicy(partyHash, "example", "1", true,
            [new FrenchCdarPartyCombination("210", "SE", "BY")]);
        var allowedParties = FrenchCdarPartyPolicyChecks.Check(partiesXml, partyPolicy);
        var deniedParties = FrenchCdarPartyPolicyChecks.Check(partiesXml, partyPolicy with { AllowedCombinations = [] });
        var staleParties = FrenchCdarPartyPolicyChecks.Check(partiesXml, partyPolicy with { InputSha256 = new string('0', 64) });
        check(allowedParties.Complete && allowedParties.Issues.Count == 0 &&
            deniedParties.Issues.Any(i => i.Rule == "CDAR-STATUS-PARTIES" && i.Severity == "error") &&
            !staleParties.Complete && !staleParties.Issues.Any(i => i.Severity == "error"),
            "CDAR status-specific party policy is applied only to the exact bound message");
        var multiPartyXml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(partiesXml).Replace("</r:ExchangedDocument>",
            "<a:RecipientTradeParty><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument>"));
        var multiPolicy = partyPolicy with { InputSha256 = Convert.ToHexString(SHA256.HashData(multiPartyXml)),
            AllowedCombinations = [new("210", "SE", "BY"), new("210", "SE", "DFH")] };
        var multiAllowed = FrenchCdarPartyPolicyChecks.Check(multiPartyXml, multiPolicy);
        var multiDenied = FrenchCdarPartyPolicyChecks.Check(multiPartyXml, multiPolicy with
        { AllowedCombinations = [new("210", "SE", "BY")] });
        check(multiAllowed.Complete && multiAllowed.Issues.Count == 0 && multiDenied.Issues.Any(i => i.Severity == "error"),
            "CDAR party policy checks every recipient when a status has multiple recipients");
        var historicalXml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(partiesXml)
            .Replace("<a:TypeCode>380</a:TypeCode>", "<a:IssuerAssignedID>INV-1</a:IssuerAssignedID><a:TypeCode>380</a:TypeCode>")
            .Replace("</a:ReferenceReferencedDocument>", "<a:SpecifiedDocumentStatus><a:ProcessConditionCode>200</a:ProcessConditionCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument>"));
        var historicalPolicy = partyPolicy with { InputSha256 = Convert.ToHexString(SHA256.HashData(historicalXml)) };
        var missingHistorical = FrenchCdarPartyPolicyChecks.Check(historicalXml, historicalPolicy);
        var historicalViolation = FrenchCdarPartyPolicyChecks.Check(historicalXml, historicalPolicy with
        { HistoricalEvents = [new FrenchCdarPartyEvent(1, 1, "INV-1", "200", "WK", "BY")] });
        check(!missingHistorical.Complete && !missingHistorical.Issues.Any(i => i.Severity == "error") &&
            historicalViolation.Issues.Any(i => i.Rule == "CDAR-STATUS-PARTIES" && i.Severity == "error"),
            "Historical CDAR event roles require event-specific evidence rather than current sender inference");
        const string message = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:IssuerAssignedID>INV-1</a:IssuerAssignedID><a:ProcessConditionCode>210</a:ProcessConditionCode></a:ReferenceReferencedDocument><a:ReferenceReferencedDocument><a:IssuerAssignedID>INV-2</a:IssuerAssignedID><a:ProcessConditionCode>212</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        var xml = Encoding.UTF8.GetBytes(message);
        var evidence = new FrenchCdarTransitionEvidence15(Convert.ToHexString(SHA256.HashData(xml)), FrenchStatusSubject.Invoice,
            new Dictionary<int, FrenchCdarPriorStatus15> { [1] = new("INV-1", "200"), [2] = new("INV-2", "200") });
        var policy = new FrenchCdarTransitionPolicy15("example", "1", new Dictionary<string, IReadOnlySet<string>>
        { ["200"] = new HashSet<string>(StringComparer.Ordinal) { "212" } });
        var checkedResult = FrenchCdar15Transitions.Check(xml, evidence, policy);
        var mismatch = FrenchCdar15Transitions.Check(xml, evidence with { PriorByReference = new Dictionary<int, FrenchCdarPriorStatus15>
        { [1] = new("OTHER", "200"), [2] = new("INV-2", "200") } }, policy);
        var stale = FrenchCdar15Transitions.Check(xml, evidence with { InputSha256 = new string('0', 64) }, policy);
        check(checkedResult.Complete && checkedResult.Issues.Count(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") == 1 &&
            !mismatch.Complete && !mismatch.Issues.Any(i => i.Severity == "error") &&
            !stale.Complete && !stale.Issues.Any(i => i.Severity == "error"),
            "Caller-authenticated transition policies require exact reference history and message binding");
        var baseline = new French15CompositeResult("incomplete", "baseline", []);
        var baseline14 = new FrenchCdar14Result("incomplete", "baseline", Convert.ToHexString(SHA256.HashData(xml)), []);
        var integrated14 = FrenchCdar15Transitions.Apply14(baseline14, xml, evidence, policy);
        var mismatched14 = FrenchCdar15Transitions.Apply14(baseline14 with { InputSha256 = new string('0', 64) }, xml, evidence, policy);
        check(integrated14.Outcome == "rejected" && integrated14.Issues.Any(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") &&
            mismatched14.Outcome == "incomplete" && !mismatched14.Issues.Any(i => i.Severity == "error"),
            "French 1.4 CDAR applies caller transition policy only to its bound message");
        var integrated = FrenchCdar15Transitions.Apply(baseline, xml, FrenchStatusSubject.Invoice, evidence, policy);
        var wrongSubject = FrenchCdar15Transitions.Apply(baseline, xml, FrenchStatusSubject.DirectoryData, evidence, policy);
        check(integrated.Outcome == "rejected" && integrated.Issues.Any(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") &&
            wrongSubject.Outcome == "incomplete" && !wrongSubject.Issues.Any(i => i.Severity == "error"),
            "The composite retains transition violations and does not apply invoice history to a different subject");
        var conflictingProfile = Encoding.UTF8.GetBytes(message.Replace("<r:AcknowledgementDocument>",
            "<r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:ereportingF10</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:AcknowledgementDocument>"));
        var wrongProfile = FrenchCdar15Transitions.Check(conflictingProfile, evidence with { InputSha256 = Convert.ToHexString(SHA256.HashData(conflictingProfile)) }, policy);
        check(!wrongProfile.Complete && !wrongProfile.Issues.Any(i => i.Severity == "error"),
            "An explicit reporting profile conflicts with invoice transition evidence");
        var unreadableFlow = Encoding.UTF8.GetBytes(message.Replace("<a:ProcessConditionCode>212</a:ProcessConditionCode>", "<a:ProcessConditionCode>501</a:ProcessConditionCode>"));
        var flowResult = FrenchCdar15Transitions.Check(unreadableFlow, evidence with { InputSha256 = Convert.ToHexString(SHA256.HashData(unreadableFlow)) }, policy);
        check(!flowResult.Complete && flowResult.Issues.Count(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") == 1,
            "Unreadable-flow status 501 is not treated as an invoice state, and independent transition findings remain");
        var priorFlow = FrenchCdar15Transitions.Check(xml, evidence with { PriorByReference = new Dictionary<int, FrenchCdarPriorStatus15>
        { [1] = new("INV-1", "501"), [2] = new("INV-2", "200") } }, policy with { AllowedSuccessors = new Dictionary<string, IReadOnlySet<string>>
        { ["501"] = new HashSet<string>(), ["200"] = new HashSet<string>() } });
        check(!priorFlow.Complete && priorFlow.Issues.Count(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") == 1,
            "A policy entry for prior flow status 501 cannot establish an invoice violation or suppress a later violation");
        var unknown = FrenchCdar15Transitions.Check(xml, evidence with { PriorByReference = new Dictionary<int, FrenchCdarPriorStatus15>
        { [1] = new("INV-1", "200"), [2] = new("INV-2", "unknown") } }, policy);
        check(!unknown.Complete && unknown.Issues.Any(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error"),
            "An unknown prior status preserves an independently established policy violation");
    }
}
