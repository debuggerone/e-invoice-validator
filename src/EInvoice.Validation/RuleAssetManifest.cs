using System.Security.Cryptography;

namespace EInvoice.Validation;

public sealed record RuleAsset(string Path, string Sha256);
public sealed record RuleAssetManifest(string Version, string Source, string License, IReadOnlyList<RuleAsset> Assets)
{
 /// <summary>Verify an extracted local bundle against a trusted manifest before registration.
 /// The bundle directory must be controlled by the application, not writable by invoice senders.</summary>
 public void Verify(string directory)
 {
  if(string.IsNullOrWhiteSpace(Version)||string.IsNullOrWhiteSpace(Source)||string.IsNullOrWhiteSpace(License)||Assets is null||Assets.Count==0)
   throw new InvalidDataException("Incomplete rule asset manifest");
  if(!Uri.TryCreate(Source,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps)
   throw new InvalidDataException("Expected HTTPS provenance");
  var root=System.IO.Path.GetFullPath(directory);
  if(!Directory.Exists(root)) throw new DirectoryNotFoundException("Rule bundle directory missing");
  if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Linked rule bundle directory");
  var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var asset in Assets)
  {
   if(asset is null||string.IsNullOrWhiteSpace(asset.Path)||asset.Path.Contains('\\')||asset.Path.Contains(':')||
      asset.Path.Split('/').Any(p=>p is "" or "." or "..")||System.IO.Path.IsPathRooted(asset.Path)||!seen.Add(asset.Path))
    throw new InvalidDataException("Invalid or duplicate rule asset path");
   if(asset.Sha256 is null||asset.Sha256.Length!=64||!asset.Sha256.All(Uri.IsHexDigit))
    throw new InvalidDataException("Invalid SHA-256 digest");
   var current=root;
   foreach(var segment in asset.Path.Split('/'))
   {
    current=System.IO.Path.Combine(current,segment);
    if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Linked rule asset");
   }
   using var stream=File.OpenRead(current);
   if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream),Convert.FromHexString(asset.Sha256)))
    throw new InvalidDataException("Rule asset checksum mismatch");
  }
 }
}
