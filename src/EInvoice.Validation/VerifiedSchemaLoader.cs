using System.Net;
using System.Xml;
using System.Xml.Schema;

namespace EInvoice.Validation;

/// <summary>Loads schema dependencies only from checksum-verified files in a trusted local bundle.</summary>
public static class VerifiedSchemaLoader
{
 public static XmlSchemaSet Load(string directory, RuleAssetManifest manifest, string entry)
 {
  manifest.Verify(directory);
  var resolver=new BundleResolver(directory,manifest.Assets);
  var uri=resolver.ResolveUri(null,entry);
  var schemas=new XmlSchemaSet { XmlResolver=resolver };
  using(var stream=(Stream)resolver.GetEntity(uri,null,typeof(Stream)))
  using(var reader=XmlReader.Create(stream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000 },uri.AbsoluteUri))
   schemas.Add(null,reader);
  schemas.Compile();
  schemas.XmlResolver=null;
  return schemas;
 }

 private sealed class BundleResolver : System.Xml.XmlResolver
 {
  private readonly Uri root;
  private readonly Dictionary<string,string> allowed;
  public BundleResolver(string directory,IReadOnlyList<RuleAsset> assets)
  {
   var full=Path.GetFullPath(directory);
   root=new Uri(Path.TrimEndingDirectorySeparator(full)+Path.DirectorySeparatorChar);
   allowed=assets.ToDictionary(x=>new Uri(root,x.Path).AbsoluteUri,x=>x.Sha256,StringComparer.Ordinal);
  }
  public override ICredentials? Credentials { set {} }
  public override Uri ResolveUri(Uri? baseUri,string? relativeUri)
  {
   if(string.IsNullOrWhiteSpace(relativeUri)) throw new XmlException("Missing schema location");
   var result=new Uri(baseUri??root,relativeUri);
   if(!result.IsFile||!allowed.ContainsKey(result.AbsoluteUri)) throw new XmlException("Schema dependency not in verified bundle");
   return result;
  }
  public override object GetEntity(Uri absoluteUri,string? role,Type? ofObjectToReturn)
  {
   if(!allowed.TryGetValue(absoluteUri.AbsoluteUri,out var hash)||!absoluteUri.IsFile)
    throw new XmlException("Unverified schema dependency");
   if(ofObjectToReturn is not null && ofObjectToReturn!=typeof(Stream)) throw new XmlException("Unsupported schema resource type");
   var bytes=File.ReadAllBytes(absoluteUri.LocalPath);
   if(!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Security.Cryptography.SHA256.HashData(bytes),Convert.FromHexString(hash)))
    throw new XmlException("Schema dependency changed");
   return new MemoryStream(bytes,false);
  }
 }
}
