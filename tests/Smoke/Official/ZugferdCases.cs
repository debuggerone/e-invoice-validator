using EInvoice.Validation;
using System.Xml;
using System.Xml.Linq;

namespace SmokeCases.Official;
internal static class ZugferdCases
{
 internal static void Run(string packageRoot,string fixturesRoot)
 {
  var registry=PortableRulePackage.Load(packageRoot);
  var validator=new Validator(new SaxonSchematron());
  int tested=0,failed=0;
  foreach(var path in Directory.EnumerateFiles(fixturesRoot,"*.xml",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
  {
   var relative=Path.GetRelativePath(fixturesRoot,path);
   var category=relative.Split(Path.DirectorySeparatorChar)[0];
   if(category.Length<2 || category[1]!='.' || category[0]<'0' || category[0]>'4') continue;
   using var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=20_000_000});
   if(reader.MoveToContent()!=XmlNodeType.Element || reader.LocalName!="CrossIndustryInvoice" || reader.NamespaceURI!="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100") continue;
   var result=registry.Validate(File.ReadAllBytes(path),"2.5.2",validator);
   tested++;
   if(!result.IsValid)
   {
    failed++;
    Console.WriteLine("FAIL "+relative);
    foreach(var issue in result.Issues) Console.WriteLine($"{issue.Stage}: {issue.Severity}: {issue.Rule} {issue.Message}");
   }
   else Console.WriteLine("PASS "+relative);
  }
  Console.WriteLine($"Official ZUGFeRD XML fixtures: {tested-failed}/{tested} passed");
  if(tested!=57 || failed!=0) throw new InvalidDataException("Official ZUGFeRD conformance run incomplete or failed");
 }
}
