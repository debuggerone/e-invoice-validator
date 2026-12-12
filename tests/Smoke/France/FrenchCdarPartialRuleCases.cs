// Standalone cases; call Run from the integrated smoke suite.
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchCdarPartialRuleCases
{
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        const string message = """
            <r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
              <r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:invoice</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext>
              <r:ExchangedDocument><a:ID>message-1</a:ID><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:SenderTradeParty><a:GlobalID schemeID="0238">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode></a:SenderTradeParty><a:IssuerTradeParty><a:GlobalID>issuer</a:GlobalID><a:RoleCode>SE</a:RoleCode></a:IssuerTradeParty><a:RecipientTradeParty><a:GlobalID schemeID="0238">0000</a:GlobalID><a:RoleCode>DFH</a:RoleCode></a:RecipientTradeParty></r:ExchangedDocument>
              <r:AcknowledgementDocument><a:TypeCode>23</a:TypeCode><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:ReferenceReferencedDocument><a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:ProcessConditionCode>210</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:SequenceNumeric>1</a:SequenceNumeric><a:ReasonCode>RETRAIT_MAN_SERV</a:ReasonCode><a:IncludedNote><a:Content>Explanation</a:Content></a:IncludedNote></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument>
            </r:CrossDomainAcknowledgementAndResponse>
            """;
        static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        static bool Has(FrenchCdar15SupplementResult result, string rule, string severity) =>
            result.Issues.Any(i => i.Rule == rule && i.Severity == severity);
        static FrenchCdar15SupplementResult Supplement(string xml, bool platform = false) => FrenchCdar15Supplement.Check(Bytes(xml), platform);

        var unknown = FrenchCdar15Supplement.CheckStatusTimestampContext(Bytes(message), null);
        var cet = FrenchCdar15Supplement.CheckStatusTimestampContext(Bytes(message), true);
        var nonCet = FrenchCdar15Supplement.CheckStatusTimestampContext(Bytes(message), false);
        check(!unknown.Complete && cet.Complete && cet.Issues.Count == 0 && Has(nonCet, "BR-FR-CDV-18", "error"),
            "Status time basis requires independent evidence");
        var uncertain = composite.CheckCdarWithTimestampEvidence(Bytes(message), false, false);
        var combined = composite.CheckCdarWithTimestampEvidence(Bytes(message), false, false,
            parisTimestampEvidence: new Dictionary<string, bool> { ["message"] = true, ["status"] = false });
        check(!uncertain.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") &&
            combined.Outcome == "rejected" && combined.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error"),
            "Composite retains a status time-basis violation only when both interpretations fail");

        var duplicateType = message.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode><a:TypeCode>23</a:TypeCode>")
            .Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>SE</a:RoleCode>");
        var duplicateResult = Supplement(duplicateType);
        check(!duplicateResult.Complete && !Has(duplicateResult, "BR-FR-CDV-CL-02", "error") && !Has(duplicateResult, "BR-FR-CDV-09", "error"),
            "Conflicting message types do not select a sender-role rule");
        var badRole = Supplement(duplicateType.Replace("<a:TypeCode>305</a:TypeCode><a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>"));
        check(Has(badRole, "BR-FR-CDV-CL-02", "error"), "An unambiguous transmission type still checks the sender role");
        var impossibleSender = Supplement(duplicateType.Replace("<a:RoleCode>SE</a:RoleCode>", "<a:RoleCode>INVALID</a:RoleCode>"));
        var ambiguousSenders = Supplement(message.Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>BAD1</a:RoleCode><a:RoleCode>BAD2</a:RoleCode>"));
        var mixedSenders = Supplement(message.Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>BAD1</a:RoleCode><a:RoleCode>DFH</a:RoleCode>"));
        var transmissionSenders = Supplement(message.Replace("<a:TypeCode>23</a:TypeCode>", "<a:TypeCode>305</a:TypeCode>")
            .Replace("<a:RoleCode>WK</a:RoleCode>", "<a:RoleCode>BY</a:RoleCode><a:RoleCode>SE</a:RoleCode>"));
        check(!impossibleSender.Complete && Has(impossibleSender, "BR-FR-CDV-CL-02", "error") &&
            !ambiguousSenders.Complete && Has(ambiguousSenders, "BR-FR-CDV-CL-02", "error") &&
            !mixedSenders.Complete && !Has(mixedSenders, "BR-FR-CDV-CL-02", "error") &&
            !transmissionSenders.Complete && Has(transmissionSenders, "BR-FR-CDV-CL-02", "error"),
            "Sender roles are rejected only when every ambiguous type and role candidate is disallowed");
        var nestedType = Supplement(duplicateType.Replace("<a:TypeCode>305</a:TypeCode><a:TypeCode>23</a:TypeCode>", "<a:TypeCode><a:Value>305</a:Value></a:TypeCode>"));
        check(!nestedType.Complete && !Has(nestedType, "BR-FR-CDV-CL-02", "error") && !Has(nestedType, "BR-FR-CDV-09", "error"),
            "Nested message type is not interpreted as a scalar");

        var sender = message.Replace("<a:GlobalID schemeID=\"0238\">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode>",
            "<a:GlobalID schemeID=\"0238\"><a:Value>0000</a:Value></a:GlobalID><a:RoleCode>DFH</a:RoleCode>");
        var senderResult = Supplement(sender);
        check(!senderResult.Complete && Has(senderResult, "BR-FR-CDV-CL-02", "information") &&
            !Has(senderResult, "BR-FR-CDV-CL-02", "error") && !Has(senderResult, "FR-PPF-G7-55", "error"),
            "Nested platform identifier leaves the sender role conflict unresolved");
        var wrongPlatformId = Supplement(sender.Replace("<a:GlobalID schemeID=\"0238\"><a:Value>0000</a:Value></a:GlobalID>", "<a:GlobalID schemeID=\"0238\">1234</a:GlobalID>"));
        var missingPlatformId = Supplement(sender.Replace("<a:GlobalID schemeID=\"0238\"><a:Value>0000</a:Value></a:GlobalID>", ""));
        check(new[] { wrongPlatformId, missingPlatformId }.All(r => !r.Complete &&
            Has(r, "BR-FR-CDV-CL-02", "information") && !Has(r, "BR-FR-CDV-CL-02", "error") &&
            Has(r, "FR-PPF-G7-55", "error")),
            "A wrong or missing platform identifier preserves the sender role conflict and its independent identifier error");
        var recipient = message.Replace("<a:GlobalID schemeID=\"0238\">0000</a:GlobalID>", "<a:GlobalID schemeID=\"0238\"><a:Value>0000</a:Value></a:GlobalID>");
        var recipientResult = Supplement(recipient, true);
        check(!recipientResult.Complete && Has(recipientResult, "BR-FR-CDV-CL-04", "information") &&
            !Has(recipientResult, "FR-PPF-G7-55", "error") && !Has(recipientResult, "FR-PPF-G7-32", "error"),
            "Nested recipient identifier is not treated as a missing or different platform identifier");
        var badRecipientRoles = Supplement(message.Replace("<a:RoleCode>DFH</a:RoleCode>", "<a:RoleCode>BAD1</a:RoleCode><a:RoleCode>BAD2</a:RoleCode>"));
        var mixedRecipient = message.Replace("<a:RoleCode>DFH</a:RoleCode>", "<a:RoleCode>BAD1</a:RoleCode><a:RoleCode>DFH</a:RoleCode>");
        var mixedRecipientRoles = Supplement(mixedRecipient);
        check(!badRecipientRoles.Complete && Has(badRecipientRoles, "BR-FR-CDV-CL-04", "error") &&
            !mixedRecipientRoles.Complete && !Has(mixedRecipientRoles, "BR-FR-CDV-CL-04", "error"),
            "Recipient roles retain an independent error only when all ambiguous candidates are outside the list and platform conflict");
        var identifiedRecipient = Supplement(mixedRecipient, true);
        var unidentifiedRecipient = Supplement(mixedRecipient.Replace("<a:GlobalID schemeID=\"0238\">0000</a:GlobalID>", ""), true);
        check(!identifiedRecipient.Complete && !Has(identifiedRecipient, "FR-PPF-G7-32", "error") &&
            !unidentifiedRecipient.Complete && Has(unidentifiedRecipient, "FR-PPF-G7-32", "error"),
            "Ambiguous recipient roles do not imply a missing role or hide a missing identifier");

        const string time = "<a:IssueDateTime><u:DateTimeString format=\"204\">20261210123000</u:DateTimeString></a:IssueDateTime>";
        var badTime = "<a:IssueDateTime><u:DateTimeString format=\"204\">bad</u:DateTimeString></a:IssueDateTime>";
        var duplicateTime = Supplement(message.Replace(time, badTime + time), true);
        var nestedTime = Supplement(message.Replace(time, "<a:IssueDateTime><u:DateTimeString format=\"204\"><a:Value>bad</a:Value></u:DateTimeString></a:IssueDateTime>"), true);
        check(!duplicateTime.Complete && !Has(duplicateTime, "FR-PPF-G7-06", "error") && !nestedTime.Complete && !Has(nestedTime, "FR-PPF-G7-06", "error"),
            "Ambiguous public-platform timestamps do not produce a format rejection");

        var b2g = message.Replace(">1234</a:GlobalID>", ">9999</a:GlobalID><a:GlobalID schemeID=\"0002\">other</a:GlobalID>");
        var b2gValid = FrenchCdarB2gRefusalReasons.Check(Bytes(b2g), true);
        var b2gUnknown = FrenchCdarB2gRefusalReasons.Check(Bytes(b2g), null);
        var b2gWrong = FrenchCdarB2gRefusalReasons.Check(Bytes(b2g), false);
        var b2b = FrenchCdarB2gRefusalReasons.Check(Bytes(message.Replace("RETRAIT_MAN_SERV", "ORDINARY")), false);
        check(b2gValid.Complete && b2gValid.Issues.Count == 0 && !b2gUnknown.Complete &&
            Has(b2gWrong, "BR-FR-CDV-CL-09", "error") && b2b.Complete,
            "B2G refusal uses an available matching sender identifier and independently supplied invoice context");
    }
}
