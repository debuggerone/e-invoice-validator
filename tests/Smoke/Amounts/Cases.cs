// Provides monetary amount cases for invoice validation.

namespace SmokeCases.Amounts;

internal static class Cases
{
    internal static (string Name, string Xml, bool Valid, string? Rule)[] All => [
     ("positive integer","<invoice>1</invoice>",true,null),
  ("positive fraction","<invoice>0.01</invoice>",true,null),
  ("small fraction","<invoice>0.000001</invoice>",true,null),
  ("upper boundary","<invoice>100</invoice>",true,null),
  ("above boundary","<invoice>100.01</invoice>",true,"TEST-002"),
  ("large amount","<invoice>999999999999999999</invoice>",true,"TEST-002"),
  ("leading plus","<invoice>+1</invoice>",true,null),
  ("leading zero","<invoice>0001</invoice>",true,null),
  ("trailing zeros","<invoice>1.000</invoice>",true,null),
  ("leading decimal point","<invoice>.5</invoice>",true,null),
  ("trailing decimal point","<invoice>5.</invoice>",true,null),
  ("zero fraction","<invoice>0.00</invoice>",false,"TEST-001"),
  ("negative zero","<invoice>-0</invoice>",false,"TEST-001"),
  ("negative integer","<invoice>-1</invoice>",false,"TEST-001"),
  ("negative fraction","<invoice>-0.01</invoice>",false,"TEST-001")
    ];
}
