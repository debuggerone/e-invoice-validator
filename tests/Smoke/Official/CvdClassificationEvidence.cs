using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

// CVD requires its own classification, while BR-CL-13 applies independently
// to each classification and its CVD diagnostic is downgraded to information.
internal static class CvdClassificationEvidence
{
    private const string Cvd = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9";
    private static readonly XNamespace Cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static string Location(XElement element) => string.Concat(element.AncestorsAndSelf().Reverse().Select(node =>
        $"/Q{{{node.Name.NamespaceName}}}{node.Name.LocalName}[{node.ElementsBeforeSelf(node.Name).Count()+1}]"));

    internal static object? Observe(byte[] xml,string hash,ProfileIdentity identity,Result result,bool negative)
    {
        if(identity.SpecificationId!=Cvd || !result.Complete || !result.IsValid) return null;
        using var stream=new MemoryStream(xml,false);
        using var reader=XmlReader.Create(stream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20_000_000 });
        var root=XDocument.Load(reader).Root;
        if(root is null) return null;
        var tag=identity.Syntax switch { InvoiceSyntax.CrossIndustryInvoice=>Ram+"ClassCode", InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote=>Cbc+"ItemClassificationCode", _=>null };
        if(tag is null) return null;
        var nodes=root.Descendants(tag).Where(n=>n.Attribute("listID") is not null).ToArray();
        var cvd=nodes.Where(n=>(string?)n.Attribute("listID")=="CVD").ToArray();
        var target=nodes.Where(n=>(string?)n.Attribute("listID")== (negative ? "INVALID-CVD-TEST" : "AA")).ToArray();
        if(nodes.Length!=2 || cvd.Length!=1 || target.Length!=1) return null;
        var findings=result.Issues.Where(i=>i.Stage=="schematron" && i.Rule=="BR-CL-13").ToArray();
        var cvdLocation=Location(cvd[0]);var targetLocation=Location(target[0]);
        if(findings.Any(i=>i.Severity!="information" || i.Location is null)) return null;
        if(findings.Count(i=>i.Location==cvdLocation)!=1 || findings.Count(i=>i.Location==targetLocation)!=(negative?1:0) || findings.Length!=(negative?2:1)) return null;
        return new {kind="cvd-separate-classification-locations",documentSha256=hash,validScheme=negative?(string?)null:"AA",targetScheme=negative?"INVALID-CVD-TEST":"AA",cvdLocation,targetLocation,negative,cvdSeverity="information",complete=true};
    }
}
