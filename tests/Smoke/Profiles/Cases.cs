// Checks invoice profile identity detection and selection.

using EInvoice.Validation;
namespace SmokeCases.Profiles;

internal static class Cases
{
    internal static int Run(Action<bool, string> check)
    {
        const string invoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        const string credit = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
        const string cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        const string rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        const string cdar = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
        const string ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        const string spec = "<c:CustomizationID>urn:test:spec</c:CustomizationID>";
        const string proc = "<c:ProfileID>urn:test:process</c:ProfileID>";
        string U(string body, string root = "Invoice", string ns = invoice) => $"<{root} xmlns='{ns}' xmlns:c='{cbc}'>{body}</{root}>";
        string C(string body) => $"<r:CrossIndustryInvoice xmlns:r='{rsm}' xmlns:a='{ram}'>{body}</r:CrossIndustryInvoice>";
        string D(string body) => $"<r:CrossDomainAcknowledgementAndResponse xmlns:r='{cdar}' xmlns:a='{ram}'>{body}</r:CrossDomainAcknowledgementAndResponse>";
        string Context(string body) => $"<r:ExchangedDocumentContext>{body}</r:ExchangedDocumentContext>";
        const string guideline = "<a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:test:cii</a:ID></a:GuidelineSpecifiedDocumentContextParameter>";
        const string process = "<a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>urn:test:process</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter>";
        (string Name, string Xml, InvoiceSyntax? Syntax, string? Spec, string? Process)[] cases = [
         ("UBL invoice",U(spec+proc),InvoiceSyntax.UblInvoice,"urn:test:spec","urn:test:process"),
   ("UBL credit note",U(spec,"CreditNote",credit),InvoiceSyntax.UblCreditNote,"urn:test:spec",null),
   ("UBL optional process",U(spec),InvoiceSyntax.UblInvoice,"urn:test:spec",null),
   ("UBL missing specification",U(proc),null,null,null),
   ("UBL duplicate specification",U(spec+spec),null,null,null),
   ("UBL duplicate process",U(spec+proc+proc),null,null,null),
   ("UBL empty specification",U("<c:CustomizationID> </c:CustomizationID>"),null,null,null),
   ("UBL empty process",U(spec+"<c:ProfileID/>"),null,null,null),
   ("UBL wrong namespace",U(spec,"Invoice","urn:fake"),null,null,null),
   ("UBL nested spoof",U("<nested>"+spec+"</nested>"),null,null,null),
   ("UBL wrong identifier namespace",U("<CustomizationID>urn:test:spec</CustomizationID>"),null,null,null),
   ("UBL nested identifier content",U("<c:CustomizationID><x>urn:test:spec</x></c:CustomizationID>"),null,null,null),
   ("UBL split simple text",U("<c:CustomizationID>urn:<![CDATA[test:]]><!-- ignored -->spec</c:CustomizationID>"),InvoiceSyntax.UblInvoice,"urn:test:spec",null),
   ("UBL mixed text",U("<c:CustomizationID>urn:<x/>test:spec</c:CustomizationID>"),null,null,null),
   ("CII profile",C(Context(guideline+process)),InvoiceSyntax.CrossIndustryInvoice,"urn:test:cii","urn:test:process"),
   ("CII optional process",C(Context(guideline)),InvoiceSyntax.CrossIndustryInvoice,"urn:test:cii",null),
   ("CII missing context",C(""),null,null,null),
   ("CII duplicate context",C(Context(guideline)+Context(guideline)),null,null,null),
   ("CII duplicate guideline",C(Context(guideline+guideline)),null,null,null),
   ("CII missing ID",C(Context("<a:GuidelineSpecifiedDocumentContextParameter/>")),null,null,null),
   ("CII duplicate process",C(Context(guideline+process+process)),null,null,null),
   ("CII missing process ID",C(Context(guideline+"<a:BusinessProcessSpecifiedDocumentContextParameter/>")),null,null,null),
   ("CDAR profile",D(Context(guideline+process)),InvoiceSyntax.CrossDomainAcknowledgementAndResponse,"urn:test:cii","urn:test:process"),
   ("CDAR optional process",D(Context(guideline)),InvoiceSyntax.CrossDomainAcknowledgementAndResponse,"urn:test:cii",null),
   ("CDAR missing profile",D(Context("")),null,null,null),
   ("Malformed XML","<Invoice>",null,null,null),
   ("DTD prohibited","<!DOCTYPE Invoice [<!ENTITY x 'abc'>]>"+U(spec),null,null,null),
   ("Unknown root","<foo/>",null,null,null),
   ("Unrecognized declaration retained",U("<c:CustomizationID>urn:unknown</c:CustomizationID>"),InvoiceSyntax.UblInvoice,"urn:unknown",null)
        ];
        foreach (var item in cases)
        {
            var result = ProfileDetection.Detect(System.Text.Encoding.UTF8.GetBytes(item.Xml));
            check(item.Syntax is null ? result.Identity is null && result.Error is not null : result.Error is null && result.Identity == new ProfileIdentity(item.Syntax.Value, item.Spec!, item.Process), "Profiles " + item.Name);
        }
        var excessive = U(spec + string.Concat(Enumerable.Repeat("<c:X/>", 500_001)));
        var bounded = ProfileDetection.Detect(System.Text.Encoding.UTF8.GetBytes(excessive));
        check(bounded.Identity is null && bounded.Error?.Message == "XML node count exceeds limit", "Profiles reject excessive node count before building a tree");
        var lateMalformed = ProfileDetection.Detect(System.Text.Encoding.UTF8.GetBytes(U(spec + spec) + "<broken>"));
        check(lateMalformed.Error?.Stage == "xml", "Malformed trailing XML takes priority over duplicate profiles");
        var unsupportedMalformed = ProfileDetection.Detect(System.Text.Encoding.UTF8.GetBytes("<unknown><broken></unknown>"));
        check(unsupportedMalformed.Error?.Stage == "xml", "Malformed XML takes priority over unsupported root");
        var tooDeep = U(spec + string.Concat(Enumerable.Repeat("<x>", 130)) + string.Concat(Enumerable.Repeat("</x>", 130)));
        check(ProfileDetection.Detect(System.Text.Encoding.UTF8.GetBytes(tooDeep)).Error?.Message == "XML nesting exceeds depth limit", "Profiles reject excessive depth");
        return cases.Length + 4;
    }
}
