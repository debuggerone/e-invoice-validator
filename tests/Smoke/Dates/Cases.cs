// Checks date validation against valid and invalid invoice values.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
namespace SmokeCases.Dates;

internal static class Cases
{
    internal static int Run(Action<bool, string> check, string folder)
    {
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element name="date" type="xs:date"/></xs:sequence></xs:complexType></xs:element></xs:schema>""")))
            schemas.Add(null, reader);
        schemas.Compile();
        var sheet = Path.Combine(folder, "Dates.xsl");
        File.WriteAllText(sheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="false()"><svrl:failed-assert id="DATE" flag="fatal"><svrl:text>Fixture rule violated</svrl:text></svrl:failed-assert></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
        var validator = new Validator(new SaxonSchematron());
        (string Xml, bool Valid)[] cases = [
        ("<invoice><date>2000-02-29</date></invoice>",true),
 ("<invoice><date>1900-02-29</date></invoice>",false),
 ("<invoice><date>2024-02-29</date></invoice>",true),
 ("<invoice><date>2025-02-29</date></invoice>",false),
 ("<invoice><date>2026-04-31</date></invoice>",false),
 ("<invoice><date>2026-04-30</date></invoice>",true),
 ("<invoice><date>2026-00-01</date></invoice>",false),
 ("<invoice><date>2026-13-01</date></invoice>",false),
 ("<invoice><date>2026-01-00</date></invoice>",false),
 ("<invoice><date>2026-01-32</date></invoice>",false),
 ("<invoice><date>2026-01-01</date></invoice>",true),
 ("<invoice><date>2026-12-31</date></invoice>",true),
 ("<invoice><date>2026-1-01</date></invoice>",false),
 ("<invoice><date>2026-01-1</date></invoice>",false),
 ("<invoice><date>2026-01-01Z</date></invoice>",true),
 ("<invoice><date>2026-01-01+14:00</date></invoice>",true),
 ("<invoice><date>2026-01-01+14:01</date></invoice>",false),
 ("<invoice><date>2026-01-01T00:00:00</date></invoice>",false),
 ("<invoice><date>0001-01-01</date></invoice>",true),
 ("<invoice><date>9999-12-31</date></invoice>",true),
 ("<invoice><date>2026-01-01-14:00</date></invoice>",true),
 ("<invoice><date>2026-01-01-14:01</date></invoice>",false),
 ("<invoice><date>2026-01-01+15:00</date></invoice>",false),
 ("<invoice><date>2026-01-01-15:00</date></invoice>",false),
 ("<invoice><date>2026-01-01+13:59</date></invoice>",true),
 ("<invoice><date>2026-01-01-13:59</date></invoice>",true),
 ("<invoice><date>2026-01-01+00:60</date></invoice>",false),
 ("<invoice><date>2026-01-01+14:<![CDATA[01]]></date></invoice>",false),
 ("<invoice><date>2026-01-01<![CDATA[+14]]>:00   </date></invoice>",true),
 ("<invoice><date>2026-01-01<![CDATA[+14]]>:01   </date></invoice>",false),
 ("<invoice><date>2026-01-01+13:<![CDATA[59]]></date></invoice>",true)
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            var item = cases[i];
            var actual = validator.Validate(System.Text.Encoding.UTF8.GetBytes(item.Xml), schemas, [sheet]);
            check(actual.IsValid == item.Valid, "Dates " + (i + 1));
        }
        var unionSchemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="dateOrInteger"><xs:union memberTypes="xs:date xs:integer"/></xs:simpleType><xs:element name="invoice"><xs:complexType><xs:simpleContent><xs:extension base="dateOrInteger"><xs:attribute name="date" type="xs:date"/></xs:extension></xs:simpleContent></xs:complexType></xs:element></xs:schema>""")))
            unionSchemas.Add(null, reader);
        unionSchemas.Compile();
        foreach (var (input, valid) in new[] { ("<invoice date='2026-01-01+14:00'>2026-01-01<![CDATA[+14:00]]></invoice>", true), ("<invoice date='2026-01-01+14:01'>42</invoice>", false), ("<invoice date='2026-01-01Z'>2026-01-01<![CDATA[+14:01]]></invoice>", false), ("<invoice date='2026-01-01Z'>42</invoice>", true) })
        {
            var actual = validator.Validate(System.Text.Encoding.UTF8.GetBytes(input), unionSchemas, [sheet]);
            check(actual.IsValid == valid, "Temporal union and attribute " + input);
        }
        return cases.Length + 4;
    }
}
