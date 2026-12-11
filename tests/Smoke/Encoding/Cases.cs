// Provides encoding edge cases for invoice validation smoke checks.

namespace SmokeCases.EncodingChecks;

internal static class Cases
{
    internal static (string Name, string Xml, bool Valid, string? Rule)[] All => [
     ("surrounding whitespace","<invoice> 5 </invoice>",true,null),
  ("tab whitespace","<invoice>\t5</invoice>",true,null),
  ("newline whitespace","<invoice>\n5</invoice>",true,null),
  ("whitespace only","<invoice>   </invoice>",false,null),
  ("CDATA","<invoice><![CDATA[1]]></invoice>",true,null),
  ("numeric entity","<invoice>&#49;</invoice>",true,null),
  ("hex entity","<invoice>&#x31;</invoice>",true,null),
  ("comment","<invoice>1<!-- comment --></invoice>",true,null),
  ("processing instruction","<?test ok?><invoice>1</invoice>",true,null),
  ("XML declaration","<?xml version='1.0'?><invoice>1</invoice>",true,null),
  ("BOM","﻿<invoice>1</invoice>",true,null),
  ("leading comment","<!--before--><invoice>1</invoice>",true,null),
  ("trailing comment","<invoice>1</invoice><!--after-->",true,null)
    ];
}
