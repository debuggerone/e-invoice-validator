// Test worker: wait for the framed request and EOF before sending a response.
using System.Buffers.Binary;
using System.Text.Json;

var input = Console.OpenStandardInput();
var header = new byte[4];
await input.ReadExactlyAsync(header);
var length = BinaryPrimitives.ReadInt32BigEndian(header);
if (length is <= 0 or > 16_384) return 1;
var metadata = new byte[length];
await input.ReadExactlyAsync(metadata);
using var request = JsonDocument.Parse(metadata);
var xmlLength = request.RootElement.GetProperty("XmlLength").GetInt32();
if (xmlLength is < 0 or > 40_000_000) return 1;
var xml = new byte[xmlLength];
await input.ReadExactlyAsync(xml);
if (input.ReadByte() != -1) return 1;
Console.Write("{\"Error\":null,\"Result\":{\"Complete\":true,\"IsValid\":true,\"Outcome\":\"valid\",\"Issues\":[]}}");
return 0;
