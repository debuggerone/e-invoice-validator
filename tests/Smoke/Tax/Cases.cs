// Checks invoice tax calculations and validation cases.

using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
namespace SmokeCases.Tax;

internal static class Cases
{
    internal static int Run(Action<bool, string> check, string folder)
    {
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element name="base" type="xs:decimal"/><xs:element name="rate" type="xs:decimal"/><xs:element name="tax" type="xs:decimal"/></xs:sequence></xs:complexType></xs:element></xs:schema>""")))
            schemas.Add(null, reader);
        schemas.Compile();
        var sheet = Path.Combine(folder, "Tax.xsl");
        File.WriteAllText(sheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="xs:decimal(invoice/rate) lt 0 or xs:decimal(invoice/tax) != round(xs:decimal(invoice/base)*xs:decimal(invoice/rate)) div 100"><svrl:failed-assert id="TAX" flag="fatal"><svrl:text>Fixture rule violated</svrl:text></svrl:failed-assert></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
        var validator = new Validator(new SaxonSchematron());
        (string Xml, bool Valid)[] cases = [
        ("<invoice><base>100</base><rate>19</rate><tax>19</tax></invoice>",true),
 ("<invoice><base>100</base><rate>7</rate><tax>7</tax></invoice>",true),
 ("<invoice><base>100</base><rate>0</rate><tax>0</tax></invoice>",true),
 ("<invoice><base>100</base><rate>19</rate><tax>18.99</tax></invoice>",false),
 ("<invoice><base>0.03</base><rate>19</rate><tax>0.01</tax></invoice>",true),
 ("<invoice><base>0.02</base><rate>19</rate><tax>0</tax></invoice>",true),
 ("<invoice><base>0.02</base><rate>19</rate><tax>0.01</tax></invoice>",false),
 ("<invoice><base>-100</base><rate>19</rate><tax>-19</tax></invoice>",true),
 ("<invoice><base>1</base><rate>19</rate><tax>0.19</tax></invoice>",true),
 ("<invoice><base>0.5</base><rate>19</rate><tax>0.10</tax></invoice>",true),
 ("<invoice><base>-0.5</base><rate>19</rate><tax>-0.09</tax></invoice>",true),
 ("<invoice><base>100</base><rate>-1</rate><tax>-1</tax></invoice>",false),
 ("<invoice><base>10</base><rate>100</rate><tax>10</tax></invoice>",true),
 ("<invoice><base>10</base><rate>0</rate><tax>0.01</tax></invoice>",false),
 ("<invoice><base>100</base><rate>7.5</rate><tax>7.50</tax></invoice>",true)
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            var item = cases[i];
            var actual = validator.Validate(System.Text.Encoding.UTF8.GetBytes(item.Xml), schemas, [sheet]);
            check(actual.IsValid == item.Valid, "Tax " + (i + 1));
        }
        // Deterministic cent mutations exercise the synthetic tax rule at rounding boundaries.
        int mutations = 0;
        foreach (decimal basis in new decimal[] { -100m, -0.5m, -0.03m, 0m, 0.02m, 0.03m, 0.5m, 100m })
            foreach (decimal rate in new decimal[] { 0m, 7m, 19m })
            {
                decimal expected = decimal.Floor(basis * rate + 0.5m) / 100m;
                foreach (decimal delta in new decimal[] { -0.01m, 0m, 0.01m })
                {
                    var xml = FormattableString.Invariant($"<invoice><base>{basis}</base><rate>{rate}</rate><tax>{expected + delta}</tax></invoice>");
                    var actual = validator.Validate(System.Text.Encoding.UTF8.GetBytes(xml), schemas, [sheet]);
                    check(actual.IsValid == (delta == 0m), "Tax mutation " + FormattableString.Invariant($"{basis}/{rate}/{delta}"));
                    mutations++;
                }
            }
        return cases.Length + mutations;
    }
}
