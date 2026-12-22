// Exercise the registry actually used by the transport, with the three digest-pinned lists.
using Peppol.Core;

var lists = OpenPeppolCodeLists.Load(args[0]);
void ParticipantId(string value) => lists.Participants.Validate(new Participant("iso6523-actorid-upis", value));
void Rejected(Action operation)
{
    try { operation(); }
    catch (ArgumentException) { return; }
    throw new Exception("Retired or malformed identifier accepted.");
}

ParticipantId("9960:10458575");
ParticipantId("9960:10458574");
Rejected(() => ParticipantId("9960:04595258"));
Rejected(() => ParticipantId("9960:1234567"));
Rejected(() => ParticipantId("9960:00000000"));
Rejected(() => ParticipantId("0193:12345678"));
const string process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
const string profile = "urn:cen.eu:en16931:2017#compliant#urn:";
foreach (var kind in new[] { "Invoice", "CreditNote" })
{
    string prefix = $"urn:oasis:names:specification:ubl:schema:xsd:{kind}-2::{kind}##{profile}";
    var current = new Capability(prefix + "xeinkauf.de:kosit:xrechnung_3.0::2.1", process);
    lists.Capabilities.Validate(current);
    Rejected(() => lists.Capabilities.Validate(new Capability(prefix + "xoev-de:kosit:standard:xrechnung_2.0::2.1", process)));
    Rejected(() => lists.Capabilities.Validate(new Capability(current.DocumentType, "urn:test:wrong-process")));
}
Console.WriteLine("Passed eDEC 9.8 participant and XRechnung process boundaries.");
