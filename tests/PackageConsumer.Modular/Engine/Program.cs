using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using EInvoice.Validation;

var schemas = new XmlSchemaSet();
using (var reader = XmlReader.Create(new StringReader("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"invoice\" type=\"xs:string\"/></xs:schema>"))) schemas.Add(null, reader);
var result = new Validator(new EmptySchematron()).Validate(Encoding.UTF8.GetBytes("<invoice>ok</invoice>"), schemas, ["local-rule"]);
if (!result.IsValid) throw new InvalidOperationException();
if (!new SchemaOnlyValidator().Check(Encoding.UTF8.GetBytes("<invoice>ok</invoice>"), schemas).SchemaConformant) throw new InvalidOperationException();

sealed class EmptySchematron : ISchematron
{
    public XDocument Evaluate(byte[] xml, string trustedStylesheet) => XDocument.Parse("<svrl:schematron-output xmlns:svrl=\"http://purl.oclc.org/dsdl/svrl\"/>");
}
