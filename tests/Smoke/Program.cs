using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
static void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); Console.WriteLine("Passed: " + name); }
var validator = new Validator(new SaxonSchematron());
Check(!validator.Validate([],new XmlSchemaSet(),[]).IsValid,"Missing rules");
var schemas = new XmlSchemaSet { XmlResolver = null };
using(var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>"""))) schemas.Add(null,reader);
schemas.Compile();
var folder = Directory.CreateTempSubdirectory("invoice-test-");
try {
 var sheet = Path.Combine(folder.FullName,"rules.xsl");
 File.WriteAllText(sheet,"""
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl" xmlns:xs="http://www.w3.org/2001/XMLSchema">
<xsl:template match="/"><svrl:schematron-output>
<xsl:if test="xs:decimal(invoice) le 0"><svrl:failed-assert id="TEST-001" flag="fatal"><svrl:text>Positive amount required</svrl:text></svrl:failed-assert></xsl:if>
<xsl:if test="xs:decimal(invoice) gt 100"><svrl:failed-assert id="TEST-002" flag="warning"><svrl:text>Large amount</svrl:text></svrl:failed-assert></xsl:if>
</svrl:schematron-output></xsl:template></xsl:stylesheet>
""");
 Result Run(string xml) => validator.Validate(Encoding.UTF8.GetBytes(xml),schemas,[sheet]);
 Check(Run("<invoice>10</invoice>").IsValid,"Valid document");
 var fatal=Run("<invoice>0</invoice>");
 Check(!fatal.IsValid && fatal.Complete && fatal.Issues.Any(i=>i.Rule=="TEST-001"),"Fatal assertion");
 var warning=Run("<invoice>101</invoice>");
 Check(warning.IsValid && warning.Issues.Any(i=>i.Rule=="TEST-002" && i.Severity=="warning"),"Warning");
 Check(!Run("<invoice>abc</invoice>").IsValid,"Invalid datatype");
 Check(!Run("<invoice>").IsValid,"Malformed XML");
 Check(!Run("<!DOCTYPE invoice [<!ENTITY x '10'>]><invoice>&x;</invoice>").IsValid,"DTD rejected");

 // Independent lexical, structural, security and business-rule cases.
 var cases = new (string Name,string Xml,bool Valid,string? Rule)[] {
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
 ("surrounding whitespace","<invoice> 5 </invoice>",true,null),
 ("tab whitespace","<invoice>\\t5</invoice>",true,null),
 ("newline whitespace","<invoice>\\n5</invoice>",true,null),
 ("zero fraction","<invoice>0.00</invoice>",false,"TEST-001"),
 ("negative zero","<invoice>-0</invoice>",false,"TEST-001"),
 ("negative integer","<invoice>-1</invoice>",false,"TEST-001"),
 ("negative fraction","<invoice>-0.01</invoice>",false,"TEST-001"),
 ("negative large","<invoice>-999999999</invoice>",false,"TEST-001"),
 ("invalid decimal 0","<invoice>1e2</invoice>",false,null),
 ("invalid decimal 1","<invoice>1E2</invoice>",false,null),
 ("invalid decimal 2","<invoice>NaN</invoice>",false,null),
 ("invalid decimal 3","<invoice>INF</invoice>",false,null),
 ("invalid decimal 4","<invoice>-INF</invoice>",false,null),
 ("invalid decimal 5","<invoice>1,00</invoice>",false,null),
 ("invalid decimal 6","<invoice>1 000</invoice>",false,null),
 ("invalid decimal 7","<invoice>1.2.3</invoice>",false,null),
 ("invalid decimal 8","<invoice>--1</invoice>",false,null),
 ("invalid decimal 9","<invoice>++1</invoice>",false,null),
 ("invalid decimal 10","<invoice>1-</invoice>",false,null),
 ("invalid decimal 11","<invoice>+</invoice>",false,null),
 ("invalid decimal 12","<invoice>-</invoice>",false,null),
 ("invalid decimal 13","<invoice>.</invoice>",false,null),
 ("invalid decimal 14","<invoice>0x10</invoice>",false,null),
 ("invalid decimal 15","<invoice>1/2</invoice>",false,null),
 ("invalid decimal 16","<invoice>€1</invoice>",false,null),
 ("invalid decimal 17","<invoice>1€</invoice>",false,null),
 ("invalid decimal 18","<invoice>true</invoice>",false,null),
 ("invalid decimal 19","<invoice>１２</invoice>",false,null),
 ("invalid decimal 20","<invoice>١٢</invoice>",false,null),
 ("invalid decimal 21","<invoice></invoice>",false,null),
 ("empty element","<invoice/>",false,null),
 ("whitespace only","<invoice>   </invoice>",false,null),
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
 ("unknown entity","<invoice>&unknown;</invoice>",false,null),
 ("invalid numeric entity","<invoice>&#0;</invoice>",false,null),
 ("external DTD","<!DOCTYPE invoice SYSTEM 'file:///nonexistent'><invoice>1</invoice>",false,null),
 ("internal DTD","<!DOCTYPE invoice><invoice>1</invoice>",false,null),
 ("external entity","<!DOCTYPE invoice [<!ENTITY x SYSTEM 'file:///nonexistent'>]><invoice>&x;</invoice>",false,null),
 ("CDATA","<invoice><![CDATA[1]]></invoice>",true,null),
 ("numeric entity","<invoice>&#49;</invoice>",true,null),
 ("hex entity","<invoice>&#x31;</invoice>",true,null),
 ("comment","<invoice>1<!-- comment --></invoice>",true,null),
 ("processing instruction","<?test ok?><invoice>1</invoice>",true,null),
 ("XML declaration","<?xml version='1.0'?><invoice>1</invoice>",true,null),
 ("UTF8 declaration","<?xml version='1.0' encoding='UTF-8'?><invoice>1</invoice>",true,null),
 ("BOM","﻿<invoice>1</invoice>",true,null),
 ("leading comment","<!--before--><invoice>1</invoice>",true,null),
 ("trailing comment","<invoice>1</invoice><!--after-->",true,null),
 ("escaped invalid text","<invoice>&lt;1</invoice>",false,null),
 ("nil not allowed","<invoice xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/>",false,null)
 };
 foreach(var item in cases) {
  var actual=Run(item.Xml);
  Check(actual.IsValid==item.Valid && (item.Rule==null || actual.Issues.Any(i=>i.Rule==item.Rule)),item.Name);
 }
 Console.WriteLine($"Executed {cases.Length+7} validation cases.");
} finally { folder.Delete(true); }
