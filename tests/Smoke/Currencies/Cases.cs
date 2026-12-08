using EInvoice.Validation;
using System.Xml;
using System.Xml.Schema;
using System.Text;
namespace SmokeCases.Currencies;
internal static class Cases {
 internal static int Run(Action<bool,string> check, string folder) {
 var schemas = new XmlSchemaSet { XmlResolver = null };
 using(var reader=XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element name="document" type="xs:string"/><xs:element name="amount" type="xs:string"/><xs:element name="tax" type="xs:string"/></xs:sequence></xs:complexType></xs:element></xs:schema>"""))) schemas.Add(null,reader);
 schemas.Compile();
 var sheet=Path.Combine(folder,"Currencies.xsl");
 File.WriteAllText(sheet,"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="not(invoice/document = ('EUR','USD','JPY','KWD','CHF')) or invoice/amount != invoice/document or (invoice/tax != '' and (invoice/tax = invoice/document or not(invoice/tax = ('EUR','USD','JPY','KWD','CHF'))))"><svrl:failed-assert id="CURRENCY" flag="fatal"><svrl:text>Fixture rule violated</svrl:text></svrl:failed-assert></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
 var validator=new Validator(new SaxonSchematron());
 (string Xml,bool Valid)[] cases=[
 ("<invoice><document>EUR</document><amount>EUR</amount><tax></tax></invoice>",true),
 ("<invoice><document>USD</document><amount>USD</amount><tax></tax></invoice>",true),
 ("<invoice><document>JPY</document><amount>JPY</amount><tax></tax></invoice>",true),
 ("<invoice><document>KWD</document><amount>KWD</amount><tax></tax></invoice>",true),
 ("<invoice><document>CHF</document><amount>CHF</amount><tax></tax></invoice>",true),
 ("<invoice><document>EUR</document><amount>USD</amount><tax></tax></invoice>",false),
 ("<invoice><document>USD</document><amount>EUR</amount><tax></tax></invoice>",false),
 ("<invoice><document>EUR</document><amount>EUR</amount><tax>USD</tax></invoice>",true),
 ("<invoice><document>USD</document><amount>USD</amount><tax>EUR</tax></invoice>",true),
 ("<invoice><document>EUR</document><amount>EUR</amount><tax>EUR</tax></invoice>",false),
 ("<invoice><document>eur</document><amount>eur</amount><tax></tax></invoice>",false),
 ("<invoice><document>ZZZ</document><amount>ZZZ</amount><tax></tax></invoice>",false),
 ("<invoice><document>EU</document><amount>EU</amount><tax></tax></invoice>",false),
 ("<invoice><document>EURO</document><amount>EURO</amount><tax></tax></invoice>",false),
 ("<invoice><document>978</document><amount>978</amount><tax></tax></invoice>",false),
 ("<invoice><document></document><amount>EUR</amount><tax></tax></invoice>",false),
 ("<invoice><document>EUR</document><amount></amount><tax></tax></invoice>",false),
 ("<invoice><document>EUR</document><amount>EUR</amount><tax>ZZZ</tax></invoice>",false),
 ("<invoice><document>JPY</document><amount>JPY</amount><tax>KWD</tax></invoice>",true),
 ("<invoice><document>KWD</document><amount>KWD</amount><tax>JPY</tax></invoice>",true)
 ];
 for(int i=0;i<cases.Length;i++) { var item=cases[i]; var actual=validator.Validate(Encoding.UTF8.GetBytes(item.Xml),schemas,[sheet]); check(actual.IsValid==item.Valid,"Currencies "+(i+1)); }
 return cases.Length;
 }
}
