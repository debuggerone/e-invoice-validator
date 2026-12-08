using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
static void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); Console.WriteLine("Passed: " + name); }
if(args.Length==2 && args[0]=="--official-assets") { SmokeCases.Official.Cases.Run(args[1]); return; }
if(args.Length==3 && args[0]=="--zugferd") { SmokeCases.Official.ZugferdCases.Run(args[1],args[2]); return; }
var validator = new Validator(new SaxonSchematron());
Check(!validator.Validate([],new XmlSchemaSet(),[]).IsValid,"Missing rules");
var schemas = new XmlSchemaSet { XmlResolver = null };
using(var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) schemas.Add(null,reader);
schemas.Compile();
var folder = Directory.CreateTempSubdirectory("invoice-test-");
try {
 var sheet = Path.Combine(folder.FullName,"rules.xsl");
 File.WriteAllText(sheet,"""
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl" xmlns:xs="http://www.w3.org/2001/XMLSchema">
<xsl:template match="/"><svrl:schematron-output>
<xsl:if test="xs:decimal(invoice) le 0"><svrl:failed-assert id="TEST-001" flag="fatal"><svrl:text>Positive amount required</svrl:text></svrl:failed-assert></xsl:if>
<xsl:if test="xs:decimal(invoice) gt 100"><svrl:failed-assert id="TEST-002" flag="warning"><svrl:text>Large amount</svrl:text></svrl:failed-assert></xsl:if>
</svrl:schematron-output></xsl:template></xsl:stylesheet>
""");
 Result Run(string xml) => validator.Validate(Encoding.UTF8.GetBytes(xml),schemas,[sheet]);
 Check(Run("<invoice>10</invoice>").IsValid,"Valid document");
 var fatal=Run("<invoice>0</invoice>");
 Check(!fatal.IsValid && fatal.Complete && fatal.Issues.Any(i=>i.Rule=="TEST-001"),"Fatal assertion");
 var warning=Run("<invoice>101</invoice>");
 Check(warning.IsValid && warning.Issues.Any(i=>i.Rule=="TEST-002" && i.Severity=="warning"),"Warning");
 Check(!Run("<invoice>abc</invoice>").IsValid,"Invalid datatype");
 Check(!Run("<invoice>").IsValid,"Malformed XML");
 Check(!Run("<!DOCTYPE invoice [<!ENTITY x '10'>]><invoice>&x;</invoice>").IsValid,"DTD rejected");

 // Independent lexical, structural, security and business-rule cases.
 (string Name,string Xml,bool Valid,string? Rule)[] cases = [
 .. SmokeCases.Amounts.Cases.All,
 .. SmokeCases.Datatypes.Cases.All,
 .. SmokeCases.XmlStructure.Cases.All,
 .. SmokeCases.Security.Cases.All,
 .. SmokeCases.Encoding.Cases.All
 ];
 foreach(var item in cases) {
  var actual=Run(item.Xml);
  Check(actual.IsValid==item.Valid && (item.Rule==null || actual.Issues.Any(i=>i.Rule==item.Rule)),item.Name);
 }
 if (cases.Length != 65) throw new Exception("Expected exactly 65 validation cases");
 var nested = Run("<invoice>" + string.Concat(Enumerable.Repeat("<a>",130)) + string.Concat(Enumerable.Repeat("</a>",130)) + "</invoice>");
 Check(!nested.Complete && nested.Issues.Any(i=>i.Stage=="xml" && i.Message=="XML nesting exceeds depth limit"),"XML nesting limit");
 var oversized=validator.Validate(new byte[40_000_001],schemas,[sheet]);
 Check(!oversized.Complete && oversized.Issues.Any(i=>i.Stage=="xml" && i.Message=="XML input exceeds byte limit"),"XML input byte limit");
 var additional = SmokeCases.Dates.Cases.Run(Check,folder.FullName) + SmokeCases.Currencies.Cases.Run(Check,folder.FullName) + SmokeCases.Rounding.Cases.Run(Check,folder.FullName) + SmokeCases.Tax.Cases.Run(Check,folder.FullName);
 if(additional != 78) throw new Exception("Expected 78 additional cases");
 var diagnostics=SmokeCases.Diagnostics.Cases.Run(Check);
 var profiles=SmokeCases.Profiles.Cases.Run(Check);
 var registry=SmokeCases.Profiles.RegistryCases.Run(Check);
 var portable=SmokeCases.Profiles.PortableCases.Run(Check);
 var assets=SmokeCases.Profiles.AssetCases.Run(Check,folder.FullName);
 var schemaCases=SmokeCases.Profiles.SchemaCases.Run(Check,folder.FullName);
 Console.WriteLine($"Executed {cases.Length+9+additional+diagnostics+profiles+registry+portable+assets+schemaCases} validation cases.");
} finally { folder.Delete(true); }
