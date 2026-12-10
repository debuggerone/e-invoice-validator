// Provides security edge cases for invoice validation smoke checks.

namespace SmokeCases.Security;

internal static class Cases
{
    internal static (string Name, string Xml, bool Valid, string? Rule)[] All => [
     ("unknown entity","<invoice>&unknown;</invoice>",false,null),
  ("invalid numeric entity","<invoice>&#0;</invoice>",false,null),
  ("external DTD","<!DOCTYPE invoice SYSTEM 'file:///nonexistent'><invoice>1</invoice>",false,null),
  ("internal DTD","<!DOCTYPE invoice><invoice>1</invoice>",false,null),
  ("external entity","<!DOCTYPE invoice [<!ENTITY x SYSTEM 'file:///nonexistent'>]><invoice>&x;</invoice>",false,null)
    ];
}
