// Checks invoice rounding and monetary validation cases.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
namespace SmokeCases.Rounding;

internal static class Cases
{
    internal static int Run(Action<bool, string> check, string folder)
    {
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element name="net" type="xs:decimal"/><xs:element name="tax" type="xs:decimal"/><xs:element name="total" type="xs:decimal"/></xs:sequence></xs:complexType></xs:element></xs:schema>""")))
            schemas.Add(null, reader);
        schemas.Compile();
        var sheet = Path.Combine(folder, "Rounding.xsl");
        File.WriteAllText(sheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="xs:decimal(invoice/net) + xs:decimal(invoice/tax) != xs:decimal(invoice/total) or (some $a in invoice/* satisfies xs:decimal($a) != round(xs:decimal($a)*100) div 100)"><svrl:failed-assert id="SUM" flag="fatal"><svrl:text>Fixture rule violated</svrl:text></svrl:failed-assert></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
        var validator = new Validator(new SaxonSchematron());
        (string Xml, bool Valid)[] cases = [
        ("<invoice><net>10</net><tax>2</tax><total>12</total></invoice>",true),
 ("<invoice><net>10</net><tax>2</tax><total>11.99</total></invoice>",false),
 ("<invoice><net>0</net><tax>0</tax><total>0</total></invoice>",true),
 ("<invoice><net>-10</net><tax>-2</tax><total>-12</total></invoice>",true),
 ("<invoice><net>-10</net><tax>2</tax><total>-8</total></invoice>",true),
 ("<invoice><net>0.01</net><tax>0.02</tax><total>0.03</total></invoice>",true),
 ("<invoice><net>0.1</net><tax>0.2</tax><total>0.3</total></invoice>",true),
 ("<invoice><net>1000000000000.01</net><tax>0.02</tax><total>1000000000000.03</total></invoice>",true),
 ("<invoice><net>10.01</net><tax>0</tax><total>10.01</total></invoice>",true),
 ("<invoice><net>10.01</net><tax>0</tax><total>10.010</total></invoice>",true),
 ("<invoice><net>1.005</net><tax>0</tax><total>1.005</total></invoice>",false),
 ("<invoice><net>1</net><tax>0.005</tax><total>1.005</total></invoice>",false),
 ("<invoice><net>1</net><tax>0</tax><total>1.001</total></invoice>",false),
 ("<invoice><net>1</net><tax>0</tax><total>0.99</total></invoice>",false),
 ("<invoice><net>-0.01</net><tax>0.01</tax><total>0</total></invoice>",true)
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            var item = cases[i];
            var actual = validator.Validate(System.Text.Encoding.UTF8.GetBytes(item.Xml), schemas, [sheet]);
            check(actual.IsValid == item.Valid, "Rounding " + (i + 1));
        }
        return cases.Length;
    }
}
