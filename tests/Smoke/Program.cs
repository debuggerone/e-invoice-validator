using EInvoice.Validation;
using System.Xml.Schema;
using System.Xml.Linq;
var result = new Validator(new Fake()).Validate([],new XmlSchemaSet(),[]);
if(result.IsValid || result.Complete) throw new Exception("Missing rule bundle must fail closed");
Console.WriteLine("Smoke test passed");
sealed class Fake : ISchematron { public XDocument Evaluate(byte[] xml,string sheet)=>throw new NotSupportedException(); }