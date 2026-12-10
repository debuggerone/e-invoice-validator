// Provides XML structure edge cases for invoice validation smoke checks.

namespace SmokeCases.XmlStructure;

internal static class Cases
{
    internal static (string Name, string Xml, bool Valid, string? Rule)[] All => [
     ("wrong root","<other>1</other>",false,null),
  ("wrong case","<Invoice>1</Invoice>",false,null),
  ("wrong namespace","<invoice xmlns='urn:wrong'>1</invoice>",false,null),
  ("child element","<invoice><amount>1</amount></invoice>",false,null),
  ("unknown attribute","<invoice foo='x'>1</invoice>",false,null),
  ("duplicate attribute","<invoice a='1' a='2'>1</invoice>",false,null),
  ("two roots","<invoice>1</invoice><invoice>2</invoice>",false,null),
  ("mismatched end","<invoice>1</other>",false,null),
  ("truncated","<invoice>1",false,null),
  ("empty document","",false,null),
  ("plain text","1",false,null),
  ("undeclared prefix","<p:invoice>1</p:invoice>",false,null),
  ("nil not allowed","<invoice xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>",false,null)
    ];
}
