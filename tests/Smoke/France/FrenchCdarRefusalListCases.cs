using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchCdarRefusalListCases
{
    internal static void Run(Action<bool, string> check)
    {
        var descriptor = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"cdarReason210B2B":["B2B","COMMON"],"cdarReason210B2G":["B2G","B2G2","COMMON"]}}""");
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

        var boundXml = Encoding.UTF8.GetBytes(xml.Replace("<a:ProcessConditionCode>210", "<a:IssuerAssignedID>invoice-1</a:IssuerAssignedID><a:ProcessConditionCode>210")
            .Replace("<a:ReasonCode>", "<a:SequenceNumeric>1</a:SequenceNumeric><a:ReasonCode>"));
        var bound = new FrenchCdar15ReasonEvidence(Convert.ToHexString(SHA256.HashData(boundXml)),
            [new("invoice-1", "1", "B2G", InvoiceIsB2g: true)]);
        var unmatched = bound with { Events = [new("other", "1", "B2G", InvoiceIsB2g: true)] };
        var stale = bound with { InputSha256 = new string('0', 64) };
        var allScopes = bound with { Events = [bound.Events[0], new("invoice-1", "1", ""), new("invoice-1", "", "")] };
        var duplicates = bound with { Events = [bound.Events[0], bound.Events[0]] };
        var clean = FrenchCdarB2gRefusalReasons.Check(boundXml, true, lists, bound);
        var missingBinding = FrenchCdarB2gRefusalReasons.Check(boundXml, false, lists, unmatched);
        var oldBinding = FrenchCdarB2gRefusalReasons.Check(boundXml, true, lists, stale);
        var listUnmatched = French15CodeListChecks.Check(boundXml, lists, null, unmatched);
        var listStale = French15CodeListChecks.Check(boundXml, lists, null, stale);
        check(clean.Complete && !missingBinding.Complete && missingBinding.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error") &&
            !oldBinding.Complete && !listUnmatched.Complete && !listStale.Complete,
            "Stale or unmatched reason records remain incomplete while separately established violations are retained");
        check(FrenchCdarB2gRefusalReasons.Check(boundXml, true, lists, allScopes).Complete &&
            !FrenchCdarB2gRefusalReasons.Check(boundXml, true, lists, duplicates).Complete,
            "Reason, detail and reference records bind uniquely and duplicate records remain incomplete");
        var multiXml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(boundXml).Replace("<a:ReasonCode>B2G</a:ReasonCode>",
            "<a:ReasonCode>B2G</a:ReasonCode><a:ReasonCode>B2G2</a:ReasonCode>"));
        var multiFacts = new FrenchCdar15ReasonEvidence(Convert.ToHexString(SHA256.HashData(multiXml)),
            [new("invoice-1", "1", "B2G"), new("invoice-1", "1", "B2G"), new("invoice-1", "1", "B2G2", InvoiceIsB2g: false)]);
        var multiResult = FrenchCdarB2gRefusalReasons.Check(multiXml, null, lists, multiFacts);
        check(!multiResult.Complete && multiResult.Issues.Any(i => i.Rule == "BR-FR-CDV-CL-09" && i.Severity == "error"),
            "Duplicate event evidence does not suppress a separate uniquely bound refusal violation");
    }
}
