using System.Xml.Schema;

namespace EInvoice.Validation;

/// <summary>A trusted, explicitly versioned rule bundle. Versions are selected by the caller, never by invoice data.</summary>
public sealed record ProfileRuleBundle(ProfileIdentity Identity, string Version, XmlSchemaSet Schemas, IReadOnlyList<string> Stylesheets);

public sealed class ProfileRuleRegistry
{
 private readonly Dictionary<(ProfileIdentity Identity,string Version),ProfileRuleBundle> bundles = new();

 public ProfileRuleRegistry(IEnumerable<ProfileRuleBundle> registrations)
 {
  ArgumentNullException.ThrowIfNull(registrations);
  foreach(var bundle in registrations)
  {
   ArgumentNullException.ThrowIfNull(bundle);
   ArgumentNullException.ThrowIfNull(bundle.Identity);
   ArgumentNullException.ThrowIfNull(bundle.Schemas);
   ArgumentNullException.ThrowIfNull(bundle.Stylesheets);
   if(string.IsNullOrWhiteSpace(bundle.Version) || string.IsNullOrWhiteSpace(bundle.Identity.SpecificationId)
      || bundle.Schemas.Count==0 || bundle.Stylesheets.Count==0 || bundle.Stylesheets.Any(string.IsNullOrWhiteSpace))
    throw new ArgumentException("Incomplete profile rule registration",nameof(registrations));
   if(!bundles.TryAdd((bundle.Identity,bundle.Version),bundle with { Stylesheets=Array.AsReadOnly(bundle.Stylesheets.ToArray()) }))
    throw new ArgumentException("Duplicate profile rule registration",nameof(registrations));
  }
 }

 public Result Validate(byte[] xml,string version,Validator validator)
 {
  ArgumentNullException.ThrowIfNull(xml);
  ArgumentNullException.ThrowIfNull(validator);
  if(string.IsNullOrWhiteSpace(version)) return new([new("configuration","error","Explicit rule version required")],false);
  var detected=ProfileDetection.Detect(xml);
  if(detected.Error is not null) return new([detected.Error],false);
  if(detected.Identity is null || !bundles.TryGetValue((detected.Identity,version),out var bundle))
   return new([new("profile","error","No registered rule bundle for exact syntax, profile, process and version")],false);
  return validator.Validate(xml,bundle.Schemas,bundle.Stylesheets);
 }
}
