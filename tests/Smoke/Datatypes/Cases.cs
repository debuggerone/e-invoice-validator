// Provides datatype edge cases for invoice validation smoke checks.

namespace SmokeCases.Datatypes;

internal static class Cases
{
    internal static (string Name, string Xml, bool Valid, string? Rule)[] All => [
     ("invalid decimal 0","<invoice>1e2</invoice>",false,null),
  ("invalid decimal 2","<invoice>NaN</invoice>",false,null),
  ("invalid decimal 3","<invoice>INF</invoice>",false,null),
  ("invalid decimal 5","<invoice>1,00</invoice>",false,null),
  ("invalid decimal 6","<invoice>1 000</invoice>",false,null),
  ("invalid decimal 7","<invoice>1.2.3</invoice>",false,null),
  ("invalid decimal 8","<invoice>--1</invoice>",false,null),
  ("invalid decimal 10","<invoice>1-</invoice>",false,null),
  ("invalid decimal 11","<invoice>+</invoice>",false,null),
  ("invalid decimal 12","<invoice>-</invoice>",false,null),
  ("invalid decimal 13","<invoice>.</invoice>",false,null),
  ("invalid decimal 14","<invoice>0x10</invoice>",false,null),
  ("invalid decimal 15","<invoice>1/2</invoice>",false,null),
  ("invalid decimal 16","<invoice>€1</invoice>",false,null),
  ("invalid decimal 18","<invoice>true</invoice>",false,null),
  ("invalid decimal 19","<invoice>１２</invoice>",false,null),
  ("invalid decimal 20","<invoice>١٢</invoice>",false,null),
  ("invalid decimal 21","<invoice></invoice>",false,null),
  ("escaped invalid text","<invoice>&lt;1</invoice>",false,null)
    ];
}
