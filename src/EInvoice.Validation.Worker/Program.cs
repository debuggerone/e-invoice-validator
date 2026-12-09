using System.Buffers.Binary;
using System.Text.Json;
using EInvoice.Validation;

// One framed request per process; no network endpoint and no invoice data in argv.
var input=Console.OpenStandardInput();
var output=Console.OpenStandardOutput();
try
{
 var header=new byte[4];
 await input.ReadExactlyAsync(header);
 int metadataLength=BinaryPrimitives.ReadInt32BigEndian(header);
 if(metadataLength is <=0 or >16_384) throw new InvalidDataException("Invalid metadata length");
 var metadata=new byte[metadataLength];
 await input.ReadExactlyAsync(metadata);
 var request=JsonSerializer.Deserialize<ValidationWorkerRequest>(metadata) ?? throw new InvalidDataException("Missing request");
 if(string.IsNullOrWhiteSpace(request.PackageRoot) || !Path.IsPathFullyQualified(request.PackageRoot) ||
    string.IsNullOrWhiteSpace(request.Version) || request.XmlLength is <0 or >40_000_000)
  throw new InvalidDataException("Invalid request");
 var xml=new byte[request.XmlLength];
 await input.ReadExactlyAsync(xml);
 var registry=PortableRulePackage.Load(request.PackageRoot);
 var result=registry.Validate(xml,request.Version,new Validator(new SaxonSchematron()));
 await JsonSerializer.SerializeAsync(output,new ValidationWorkerResponse(result,null));
 await output.FlushAsync();
 return 0;
}
catch(Exception e) when(e is IOException or InvalidOperationException or ArgumentException or JsonException or UnauthorizedAccessException or System.Xml.XmlException or System.Xml.Schema.XmlSchemaException)
{
 await JsonSerializer.SerializeAsync(output,new ValidationWorkerResponse(null,e.GetType().Name));
 await output.FlushAsync();
 return 1;
}
