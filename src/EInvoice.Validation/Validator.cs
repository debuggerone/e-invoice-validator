using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
  // Some platform XSD parsers accept offsets beyond the XML Schema limit.
  // Check only schema-typed temporal values, never arbitrary invoice strings.
  var elementText = new Stack<StringBuilder>();
  void CheckTimezone(string value, IXmlSchemaInfo? info) {
   var code = (info?.MemberType ?? info?.SchemaType)?.Datatype?.TypeCode;
   if (code is not (XmlTypeCode.Date or XmlTypeCode.DateTime or XmlTypeCode.Time or XmlTypeCode.GYear or XmlTypeCode.GYearMonth or XmlTypeCode.GMonth or XmlTypeCode.GMonthDay or XmlTypeCode.GDay)) return;
   var match = Regex.Match(value.Trim(), @"[+-]([0-9]{2}):([0-9]{2})$");
   if (!match.Success) return;
   int hours = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
   int minutes = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
   if (hours > 14 || minutes > 59 || (hours == 14 && minutes != 0))
    issues.Add(new("xsd","error","Timezone offset exceeds XML Schema limits"));
  }
  try { using var stream = new MemoryStream(xml); using var reader = XmlReader.Create(stream,settings); while(reader.Read()) {
   if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0 && !schemas.GlobalElements.Contains(new XmlQualifiedName(reader.LocalName, reader.NamespaceURI))) {
    issues.Add(new("xsd","error","Root element is not declared in the selected schema bundle"));
   }
   if (reader.NodeType == XmlNodeType.Element) {
    bool empty = reader.IsEmptyElement;
    if (reader.HasAttributes) {
     while (reader.MoveToNextAttribute()) CheckTimezone(reader.Value, reader.SchemaInfo);
     reader.MoveToElement();
    }
    if (empty) CheckTimezone("",reader.SchemaInfo);
    else elementText.Push(new StringBuilder());
   } else if (reader.NodeType == XmlNodeType.EndElement && elementText.Count > 0) {
    CheckTimezone(elementText.Pop().ToString(),reader.SchemaInfo);
   } else if (elementText.Count > 0 && reader.NodeType is (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)) {
    elementText.Peek().Append(reader.Value);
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