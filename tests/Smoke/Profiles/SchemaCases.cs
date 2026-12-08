using EInvoice.Validation;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Schema;
namespace SmokeCases.Profiles;
internal static class SchemaCases {
 internal static int Run(Action<bool,string> check,string folder) {
  var root=Directory.CreateDirectory(Path.Combine(folder,"schema-loader")).FullName;
  const string child="""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="Amount"><xs:restriction base="xs:decimal"/></xs:simpleType></xs:schema>""";
  string Main(string location)=>$"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:include schemaLocation="{location}"/><xs:element name="invoice" type="Amount"/></xs:schema>""";
  File.WriteAllText(Path.Combine(root,"child.xsd"),child);
  File.WriteAllText(Path.Combine(root,"main.xsd"),Main("child.xsd"));
  RuleAsset Asset(string file)=>new(file,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,file)))));
  RuleAssetManifest Manifest(params string[] files)=>new("test","https://example.org","fixture",files.Select(Asset).ToArray());
  bool Reject(RuleAssetManifest m,string entry) { try { VerifiedSchemaLoader.Load(root,m,entry); return false; } catch(Exception e) when(e is XmlException or XmlSchemaException or InvalidDataException or IOException) { return true; } }
  var schema=VerifiedSchemaLoader.Load(root,Manifest("main.xsd","child.xsd"),"main.xsd");
  check(schema.IsCompiled&&schema.GlobalElements.Contains(new XmlQualifiedName("invoice")),"Verified schema includes");
  check(Reject(Manifest("main.xsd"),"main.xsd"),"Verified schema rejects unlisted include");
  check(Reject(Manifest("main.xsd","child.xsd"),"absent.xsd"),"Verified schema rejects unknown entry");
  File.WriteAllText(Path.Combine(root,"main.xsd"),Main("https://example.org/child.xsd"));
  check(Reject(Manifest("main.xsd","child.xsd"),"main.xsd"),"Verified schema rejects network include");
  File.WriteAllText(Path.Combine(root,"main.xsd"),Main("../child.xsd"));
  check(Reject(Manifest("main.xsd","child.xsd"),"main.xsd"),"Verified schema rejects external local include");
  File.WriteAllText(Path.Combine(root,"main.xsd"),Main("child.xsd"));
  var pinned=Manifest("main.xsd","child.xsd");
  File.AppendAllText(Path.Combine(root,"child.xsd")," ");
  check(Reject(pinned,"main.xsd"),"Verified schema rejects changed dependency");
  const string signature="""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:test:signature"><xs:element name="Signature" type="xs:string"/></xs:schema>""";
  const string importing="""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:sig="urn:test:signature"><xs:import namespace="urn:test:signature"/><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element ref="sig:Signature"/></xs:sequence></xs:complexType></xs:element></xs:schema>""";
  File.WriteAllText(Path.Combine(root,"signature.xsd"),signature);
  File.WriteAllText(Path.Combine(root,"importing.xsd"),importing);
  var imports=Manifest("signature.xsd","importing.xsd");
  check(Reject(imports,"importing.xsd"),"Verified schema rejects unresolved namespace import");
  var withPreload=VerifiedSchemaLoader.Load(root,imports,"importing.xsd",["signature.xsd"]);
  check(withPreload.IsCompiled&&withPreload.GlobalElements.Contains(new XmlQualifiedName("Signature","urn:test:signature")),"Verified schema preloads namespace import");
  bool unlistedRejected=false;
  try { VerifiedSchemaLoader.Load(root,Manifest("importing.xsd"),"importing.xsd",["signature.xsd"]); }
  catch(XmlException) { unlistedRejected=true; }
  check(unlistedRejected,"Verified schema rejects unlisted preload");
  return 9;
 }
}
