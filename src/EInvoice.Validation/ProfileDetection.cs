using System.Xml;
using System.Xml.Linq;

namespace EInvoice.Validation;

public enum InvoiceSyntax { UblInvoice, UblCreditNote, CrossIndustryInvoice }
public sealed record ProfileIdentity(InvoiceSyntax Syntax, string SpecificationId, string? ProcessId);
public sealed record ProfileDetectionResult(ProfileIdentity? Identity, Issue? Error);

/// <summary>Extracts declared identifiers; does not assert compliance or select a fallback profile.</summary>
public static class ProfileDetection
{
 private static readonly XNamespace Cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
 private static readonly XNamespace Rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
 private static readonly XNamespace Ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

 public static ProfileDetectionResult Detect(byte[] xml)
 {
  ArgumentNullException.ThrowIfNull(xml);
  static ProfileDetectionResult Fail(string message) => new(null,new Issue("profile","error",message));
  // Detection precedes Validator.Validate, so enforce the same byte limit here.
  if(xml.Length > 40_000_000) return new(null,new Issue("xml","error","XML input exceeds byte limit"));
  try
  {
   // Detection builds a tree before the validation pipeline runs. Check depth
   // before allocating that tree, using the same DTD and character limits.
   using(var scanStream=new MemoryStream(xml,false))
   using(var scan=XmlReader.Create(scanStream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000 })) {
    int nodes=0;
    while(scan.Read()) {
     if(scan.Depth > 128) return new(null,new Issue("xml","error","XML nesting exceeds depth limit"));
     nodes+=1+scan.AttributeCount;
     if(nodes > 500_000) return new(null,new Issue("xml","error","XML node count exceeds limit"));
    }
   }
   using var stream=new MemoryStream(xml,false);
   using var reader=XmlReader.Create(stream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000 });
   var root=XDocument.Load(reader).Root;
   if(root is null) return Fail("Missing document root");
   InvoiceSyntax syntax;
   XElement[] specifications, processes;
   if(root.Name==XName.Get("Invoice","urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
      root.Name==XName.Get("CreditNote","urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
   {
    syntax=root.Name.LocalName=="Invoice"?InvoiceSyntax.UblInvoice:InvoiceSyntax.UblCreditNote;
    specifications=root.Elements(Cbc+"CustomizationID").ToArray();
    processes=root.Elements(Cbc+"ProfileID").ToArray();
   }
   else if(root.Name==Rsm+"CrossIndustryInvoice")
   {
    syntax=InvoiceSyntax.CrossIndustryInvoice;
    var contexts=root.Elements(Rsm+"ExchangedDocumentContext").ToArray();
    if(contexts.Length!=1) return Fail("Expected exactly one document context");
    var guideline=contexts[0].Elements(Ram+"GuidelineSpecifiedDocumentContextParameter").ToArray();
    var process=contexts[0].Elements(Ram+"BusinessProcessSpecifiedDocumentContextParameter").ToArray();
    if(guideline.Length!=1 || process.Length>1) return Fail("Missing or ambiguous context parameter");
    specifications=guideline[0].Elements(Ram+"ID").ToArray();
    processes=process.SelectMany(x=>x.Elements(Ram+"ID")).ToArray();
    if(process.Length==1 && processes.Length!=1) return Fail("Missing or ambiguous business process ID");
   }
   else return Fail("Unsupported document root");
   if(specifications.Length!=1 || processes.Length>1) return Fail("Missing or ambiguous profile identifiers");
   if(specifications[0].HasElements || processes.Any(x=>x.HasElements)) return Fail("Profile identifiers must be simple text");
   var spec=specifications[0].Value;
   var proc=processes.SingleOrDefault()?.Value;
   if(string.IsNullOrWhiteSpace(spec) || (proc is not null && string.IsNullOrWhiteSpace(proc))) return Fail("Empty profile identifier");
   return new(new(syntax,spec,proc),null);
  }
  catch(XmlException e) { return new(null,new Issue("xml","error",e.Message){Line=e.LineNumber,Column=e.LinePosition}); }
 }
}
