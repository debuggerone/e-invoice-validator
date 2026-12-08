using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;
internal static class Cases {
 internal static void Run(string extracted) {
  var kosit=Path.Combine(extracted,"xrechnung-3.0.2-validator-configuration-2026-08-31");
  // Inventory comes only from the fresh, checksum-verified CI extraction.
  // This is an integration probe, not a production trust manifest.
  var assets=Directory.EnumerateFiles(kosit,"*",SearchOption.AllDirectories)
   .Select(p=>new RuleAsset(Path.GetRelativePath(kosit,p).Replace(Path.DirectorySeparatorChar,'/'),Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))))).ToArray();
  var manifest=new RuleAssetManifest("2026-08-31","https://github.com/itplr-kosit/validator-configuration-xrechnung","See upstream notices",assets);
  var entries=new[]{
   ("resources/ubl/2.1/xsd/maindoc/UBL-Invoice-2.1.xsd","Invoice","urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"),
   ("resources/ubl/2.1/xsd/maindoc/UBL-CreditNote-2.1.xsd","CreditNote","urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"),
   ("resources/cii/16b/xsd/CrossIndustryInvoice_100pD16B.xsd","CrossIndustryInvoice","urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100")
  };
  var engine=new SaxonSchematron();
  var validator=new Validator(engine);
  foreach(var (entry,name,ns) in entries) {
   var schemas=VerifiedSchemaLoader.Load(kosit,manifest,entry,name=="CrossIndustryInvoice" ? null :
    ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"],name=="CrossIndustryInvoice" ? null :
    ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"]);
   if(!schemas.IsCompiled||!schemas.GlobalElements.Contains(new XmlQualifiedName(name,ns))) throw new Exception("Official schema root missing: "+name);
   var bytes=System.Text.Encoding.UTF8.GetBytes($"<{name} xmlns='{ns}'/>");
   var sheet=Path.Combine(kosit,name=="CrossIndustryInvoice"?"resources/cii/16b/xsl/EN16931-CII-validation.xsl":"resources/ubl/2.1/xsl/EN16931-UBL-validation.xsl");
   var result=validator.Validate(bytes,schemas,[sheet]);
   if(result.IsValid||!result.Issues.Any(x=>x.Stage=="xsd"&&x.Severity=="error")) throw new Exception("Official schema accepted empty "+name);
   Console.WriteLine("Official schema compiled and rejected empty "+name);
  }
  XNamespace svrl="http://purl.oclc.org/dsdl/svrl";
  foreach(var (folder,sheet,name,ns) in new[]{
    ("en16931-ubl-1.3.17","xslt/EN16931-UBL-validation.xslt","Invoice",entries[0].Item3),
    ("en16931-cii-1.3.17","xslt/EN16931-CII-validation.xslt","CrossIndustryInvoice",entries[2].Item3)
  }) {
   var bytes=System.Text.Encoding.UTF8.GetBytes($"<{name} xmlns='{ns}'/>");
   var report=engine.Evaluate(bytes,Path.Combine(extracted,folder,sheet));
   if(report.Root?.Name!=svrl+"schematron-output"||!report.Descendants(svrl+"failed-assert").Any()) throw new Exception("Official Schematron did not reject empty "+name);
   Console.WriteLine("Official Schematron emitted failed assertions for "+name);
  }
 }
}
