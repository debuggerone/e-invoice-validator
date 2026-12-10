// Checks standalone validation and SDK packages from a consumer application.

using System.Text;
using System.Xml;
using System.Xml.Schema;
using EInvoice.Validation;

var schemas = new XmlSchemaSet();
using (var reader = XmlReader.Create(new StringReader("""
    <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
      <xs:element name="invoice" type="xs:decimal"/>
    </xs:schema>
    """)))
    schemas.Add(null, reader);

var stylesheet = Path.Combine(AppContext.BaseDirectory, "consumer-rules.xsl");
File.WriteAllText(stylesheet, """
    <xsl:stylesheet version="2.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                    xmlns:svrl="http://purl.oclc.org/dsdl/svrl">
      <xsl:template match="/">
        <svrl:schematron-output>
          <xsl:if test="invoice = 2">
            <svrl:failed-assert id="CONSUMER-01" flag="error"><svrl:text>Rejected</svrl:text></svrl:failed-assert>
          </xsl:if>
        </svrl:schematron-output>
      </xsl:template>
    </xsl:stylesheet>
    """);
var validator = new Validator(new SaxonSchematron());
var valid = validator.Validate(Encoding.UTF8.GetBytes("<invoice>1</invoice>"), schemas, [stylesheet]);
var invalid = validator.Validate(Encoding.UTF8.GetBytes("<invoice>2</invoice>"), schemas, [stylesheet]);
if (!valid.IsValid || !valid.Complete || invalid.IsValid || !invalid.Complete ||
    !invalid.Issues.Any(issue => issue.Rule == "CONSUMER-01" && issue.Severity == "error"))
    throw new InvalidOperationException("Standalone validation package returned unexpected results");
Console.WriteLine("Standalone EInvoice.Validation package consumed successfully.");
