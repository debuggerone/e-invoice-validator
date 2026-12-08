using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
namespace EInvoice.Validation;
public record Issue(string Stage, string Severity, string Message, string? Rule = null);
public record Result(IReadOnlyList<Issue> Issues, bool Complete) {
 public bool IsValid => Complete && !Issues.Any(x => x.Severity != "warning");
}
public interface ISchematron { XDocument Evaluate(byte[] xml, string trustedStylesheet); }
public sealed class Validator(ISchematron schematron) {
 public Result Validate(byte[] xml, XmlSchemaSet schemas, IReadOnlyList<string> stylesheets) {
  ArgumentNullException.ThrowIfNull(xml);
  var issues = new List<Issue>();
  if (schemas.Count == 0 || stylesheets.Count == 0) return new([new("configuration","error","Missing rule bundle")],false);
  schemas.Compile();
  var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000, ValidationType = ValidationType.Schema, Schemas = schemas };
  settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
  settings.ValidationEventHandler += (_, e) => issues.Add(new("xsd", e.Severity == XmlSeverityType.Error ? "error" : "warning", e.Message));
  try { using var stream = new MemoryStream(xml); using var reader = XmlReader.Create(stream,settings); while(reader.Read()) {
   if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0 && !schemas.GlobalElements.Contains(new XmlQualifiedName(reader.LocalName, reader.NamespaceURI))) {
    issues.Add(new("xsd","error","Root element is not declared in the selected schema bundle"));
   }
  } }
  catch(XmlException e) { issues.Add(new("xml","error",e.Message)); }
  if(issues.Any(x=>x.Severity=="error")) return new(issues,false);
  XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
  foreach(var sheet in stylesheets) {
   var report = schematron.Evaluate(xml,sheet);
   if(report.Root?.Name != svrl+"schematron-output") { issues.Add(new("schematron","error","Invalid SVRL output")); return new(issues,false); }
   foreach(var item in report.Descendants().Where(x=>x.Name==svrl+"failed-assert" || x.Name==svrl+"successful-report")) {
    var flag = ((string?)item.Attribute("flag") ?? (string?)item.Attribute("role") ?? "").ToLowerInvariant();
    issues.Add(new("schematron",flag=="warning"?"warning":"error",item.Element(svrl+"text")?.Value ?? item.Value,(string?)item.Attribute("id")));
   }
  }
  return new(issues,true);
 }
}