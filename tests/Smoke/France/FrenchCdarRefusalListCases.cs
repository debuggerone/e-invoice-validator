using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchCdarRefusalListCases
{
    internal static void Run(Action<bool, string> check)
    {
        var descriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason210B2B":["B2B","COMMON"],"cdarReason210B2G":["B2G","COMMON"]}}""");
        var lists = French15CodeLists.Load(descriptor, Convert.ToHexString(SHA256.HashData(descriptor)));
        const string xml = """<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocument><a:SenderTradeParty><a:GlobalID schemeID="0238">9999</a:GlobalID></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:ProcessConditionCode>210</a:ProcessConditionCode><a:SpecifiedDocumentStatus><a:ReasonCode>B2G</a:ReasonCode></a:SpecifiedDocumentStatus></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>""";
        FrenchCdar15SupplementResult Check(string value, bool? b2g, French15CodeLists? selected) =>
            FrenchCdarB2gRefusalReasons.Check(Encoding.UTF8.GetBytes(value), b2g, selected);
        var valid = Check(xml, true, lists);
        var wrongSender = Check(xml.Replace(">9999<", ">1234<"), true, lists);
        var wrongInvoice = Check(xml, false, lists);
        var missingFacts = Check(xml, null, lists);
        var otherStatus = Check(xml.Replace(">210<", ">207<"), true, lists);
        check(valid.Complete && valid.Issues.Count == 0,
            "Trusted B2G-only refusal codes can be assessed without inventing a note requirement");
        check(wrongSender.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") &&
            wrongInvoice.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") && !missingFacts.Complete,
            "B2G-only refusal codes require the sender and invoice context");
        check(!otherStatus.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error"),
            "A refusal-column distinction is not applied to another status");
    }
}
