using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using System.Text;
using EInvoice.Validation;
namespace SmokeCases.Diagnostics;
internal static class Cases {
 private sealed class Stub(Func<string,XDocument> evaluate) : ISchematron {
  public XDocument Evaluate(byte[] xml,string sheet) => evaluate(sheet);
 }
 internal static int Run(Action<bool,string> check) {
  var schemas=new XmlSchemaSet { XmlResolver=null };
  using(var r=XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) schemas.Add(null,r);
  var xml=System.Text.Encoding.UTF8.GetBytes("<invoice>1</invoice>");
  const string empty="""<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"/>""";
  const string report="""<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><svrl:failed-assert id="R1" location="/invoice" test="false()" flag="warning"><svrl:text>Warning</svrl:text></svrl:failed-assert></svrl:schematron-output>""";
  var validator=new Validator(new Stub(s=>XDocument.Parse(s=="first"?empty:report)));
  var result=validator.Validate(xml,schemas,["first","second"]);
  var issue=result.Issues.Single();
  check(result.IsValid,"Diagnostics warning remains valid");
  check(issue.Rule=="R1","Diagnostics rule ID");
  check(issue.Location=="/invoice","Diagnostics XPath");
  check(issue.Test=="false()","Diagnostics expression");
  check(issue.StylesheetIndex==1,"Diagnostics stylesheet index");
  // Official XRechnung uses information for non-blocking business-rule messages.
  foreach(var (attribute, level, expected, valid) in new (string,string,string,bool)[] {
   ("flag","information","information",true), ("flag","info","information",true),
   ("role","information","information",true), ("flag","warn","warning",true),
   ("flag","fatal","error",false), ("flag","unknown","error",false)
  }) {
   var severityReport = $"<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'><svrl:failed-assert id='R2' {attribute}='{level}'><svrl:text>Diagnostic</svrl:text></svrl:failed-assert></svrl:schematron-output>";
   var actual = new Validator(new Stub(_=>XDocument.Parse(severityReport))).Validate(xml,schemas,["first"]);
   check(actual.Complete && actual.IsValid==valid && actual.Issues.Single().Severity==expected,"Diagnostics severity "+attribute+"="+level);
  }
  var bad=new Validator(new Stub(_=>throw new IOException("private path"))).Validate(xml,schemas,["first"]);
  check(!bad.IsValid&&!bad.Complete,"Diagnostics failed execution incomplete");
  check(bad.Issues.Single().StylesheetIndex==0&&!bad.Issues.Single().Message.Contains("private path"),"Diagnostics execution context without path");
  var malformed=new Validator(new Stub(_=>XDocument.Parse("<wrong/>"))).Validate(xml,schemas,["first"]);
  check(!malformed.Complete&&malformed.Issues.Single().StylesheetIndex==0,"Diagnostics invalid SVRL");
  var invalid=validator.Validate(System.Text.Encoding.UTF8.GetBytes("<invoice>abc</invoice>"),schemas,["first"]);
  check(invalid.Issues.Any(i=>i.Stage=="xsd"&&i.Line>0&&i.Column>0),"Diagnostics schema coordinates");
  var broken=validator.Validate(System.Text.Encoding.UTF8.GetBytes("<invoice>"),schemas,["first"]);
  check(broken.Issues.Any(i=>i.Stage=="xml"&&i.Line>0&&i.Column>0),"Diagnostics XML coordinates");
  // Each parallel caller owns its schema set; the shared validator must not mix diagnostics.
  var parallelValidator = new Validator(new Stub(_=>XDocument.Parse(empty)));
  var outcomes = new bool[64];
  Parallel.For(0,outcomes.Length,i=>{
   var localSchemas=new XmlSchemaSet { XmlResolver=null };
   using(var reader=XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) localSchemas.Add(null,reader);
   localSchemas.Compile();
   var valid=i%2==0;
   var bytes=System.Text.Encoding.UTF8.GetBytes(valid?"<invoice>1</invoice>":"<invoice>abc</invoice>");
   var actual=parallelValidator.Validate(bytes,localSchemas,["first"]);
   outcomes[i]=valid ? actual.IsValid && actual.Complete && actual.Issues.Count==0
                     : !actual.IsValid && !actual.Complete && actual.Issues.Any(x=>x.Stage=="xsd");
  });
  check(outcomes.All(x=>x),"Parallel validation isolates per-document diagnostics");
  return 17;
 }
}
