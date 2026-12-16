// Tests routing identity binding; the synthetic XML is not a conformance fixture.

using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Peppol.Client;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class DocumentRoutingTests
{
    private const string Billing = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
    private const string Process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
    private const string Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private const string ApplicationResponse = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
    private static readonly Participant Party = new("iso6523-actorid-upis", "0088:1234567890128");

    private static string Namespace(string root) => $"urn:oasis:names:specification:ubl:schema:xsd:{root}-2";
    private static Capability BillingCapability(string root, string process = Process) => new($"{Namespace(root)}::{root}##{Billing}::2.1", process);
    private static Message BillingMessage(string root, Capability capability, string spec = Billing, string process = Process) =>
        new("test", Party, Party, capability, Encoding.UTF8.GetBytes($"<{root} xmlns='{Namespace(root)}' xmlns:cbc='{Cbc}'><cbc:CustomizationID>{spec}</cbc:CustomizationID><cbc:ProfileID>{process}</cbc:ProfileID></{root}>"));

    [Theory]
    [InlineData("Invoice", "CreditNote")]
    [InlineData("CreditNote", "Invoice")]
    public void BillingRoutingBindsSyntaxProfileAndProcess(string root, string otherRoot)
    {
        var capability = BillingCapability(root);
        PeppolBillingValidation.ValidateRouting(BillingMessage(root, capability));
        Assert.Throws<InvalidDataException>(() => PeppolBillingValidation.ValidateRouting(BillingMessage(root, BillingCapability(otherRoot))));
        Assert.Throws<InvalidDataException>(() => PeppolBillingValidation.ValidateRouting(BillingMessage(root, capability, process: "urn:wrong")));
        Assert.Throws<InvalidDataException>(() => PeppolBillingValidation.ValidateRouting(BillingMessage(root, capability, spec: "urn:wrong")));
        Assert.Throws<InvalidDataException>(() => PeppolBillingValidation.ValidateRouting(BillingMessage(root, capability with { DocumentType = capability.DocumentType.Replace($"::{root}##", $"::{root}Extra##") })));
    }

    [Fact]
    public void BillingValidatorChecksRoutingBeforeExecutingSelectedSyntaxRules()
    {
        // A permissive, synthetic package exercises integration, not official profile conformance.
        var directory = Path.Combine(Path.GetTempPath(), "billing-routing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var artifacts = new JsonObject();
            void Asset(string name, string content)
            {
                var bytes = Encoding.UTF8.GetBytes(content);
                File.WriteAllBytes(Path.Combine(directory, name), bytes);
                artifacts[name] = new JsonObject { ["path"] = name, ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ["source"] = "https://example.org/test", ["license"] = "Test fixture", ["distribution"] = "download" };
            }
            Asset("rules.xsl", """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>""");
            var profiles = new JsonObject();
            foreach (var root in new[] { "Invoice", "CreditNote" })
            {
                var schema = root + ".xsd";
                Asset(schema, $"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{Namespace(root)}"><xs:element name="{root}"><xs:complexType><xs:sequence><xs:any namespace="##any" processContents="skip" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:schema>""");
                profiles[root] = new JsonObject
                {
                    ["syntax"] = "Ubl" + root, ["documentIdentifiers"] = new JsonArray(Billing), ["processIdentifiers"] = new JsonArray(Process),
                    ["steps"] = JsonNode.Parse($$"""[{"id":"schema","type":"xsd","artifact":"{{schema}}","resultFormat":"schema-diagnostics","onFailure":"stop"},{"id":"rules","type":"xslt","artifact":"rules.xsl","resultFormat":"svrl","onFailure":"continue"}]""")
                };
            }
            var manifest = new JsonObject { ["schemaVersion"] = 1, ["standard"] = "peppol", ["version"] = "3.0.22", ["artifacts"] = artifacts, ["profiles"] = profiles };
            File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest.ToJsonString());
            var validator = new PeppolBillingValidation(directory);
            foreach (var (root, other) in new[] { ("Invoice", "CreditNote"), ("CreditNote", "Invoice") })
            {
                Assert.True(validator.Validate(BillingMessage(root, BillingCapability(root))).IsValid);
                Assert.Throws<InvalidDataException>(() => validator.Validate(BillingMessage(root, BillingCapability(other))));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("invoice_response", "invoice_response", 111)]
    [InlineData("mlr", "mlr", 71)]
    public void ResponseRoutingBindsDocumentAndProcess(string transaction, string processName, int kind)
    {
        var customization = $"urn:fdc:peppol.eu:poacc:trns:{transaction}:3";
        var process = $"urn:fdc:peppol.eu:poacc:bis:{processName}:3";
        var capability = new Capability($"{ApplicationResponse}::ApplicationResponse##{customization}::2.1", process);
        byte[] Payload(string profile) => Encoding.UTF8.GetBytes($"<ApplicationResponse xmlns='{ApplicationResponse}' xmlns:cbc='{Cbc}'><cbc:CustomizationID>{customization}</cbc:CustomizationID><cbc:ProfileID>{profile}</cbc:ProfileID></ApplicationResponse>");
        var message = new Message("test", Party, Party, capability, Payload(process));
        Assert.Equal(kind, PeppolResponseRulesProfile.Kind(capability));
        PeppolResponseRulesProfile.ValidateRouting(message);
        Assert.Throws<InvalidDataException>(() => PeppolResponseRulesProfile.ValidateRouting(message with { Payload = Payload("urn:wrong") }));
        Assert.Throws<InvalidDataException>(() => PeppolResponseRulesProfile.ValidateRouting(message with { Capability = capability with { DocumentType = capability.DocumentType.Replace("::2.1", "::2.0") } }));
    }

    [Fact]
    public void GeneratedResponsesRetainTheirCorrelationIdentifiers()
    {
        var sender = new InvoiceResponseParty("0088", "1234567890128", "Buyer");
        var receiver = new InvoiceResponseParty("0088", "1234567890128", "Seller");
        var invoice = PeppolInvoiceResponse.Parse(PeppolInvoiceResponseWriter.Write(
            new InvoiceResponseDraft("response-1", new DateOnly(2026, 1, 2), sender, receiver, "invoice-1", "AP") { DocumentTypeCode = "380" }));
        Assert.Equal("invoice-1", invoice.InvoiceId);
        Assert.Equal("380", invoice.DocumentTypeCode);
        Assert.Equal("AP", invoice.StatusCode);

        var mlr = new PeppolMessageLevelResponse("response-2", new DateOnly(2026, 1, 2),
            new MessageLevelParty("0088", "1234567890128"), new MessageLevelParty("0088", "1234567890128"), "envelope-1", "AB");
        var parsed = PeppolMessageLevelResponse.Parse(mlr.Write());
        Assert.Equal("envelope-1", parsed.OriginalEnvelopeId);
        Assert.Equal("AB", parsed.StatusCode);
    }

    [Theory]
    [InlineData("10:15:30.5")]
    [InlineData("10:15:30.125Z")]
    [InlineData("10:15:30.123456+01:00")]
    public void ResponseTimesPreserveFractionAndZone(string time)
    {
        var party = new MessageLevelParty("0088", "1234567890128");
        var response = new PeppolMessageLevelResponse("response-2", new DateOnly(2026, 1, 2),
            party, party, "envelope-1", "AB") { IssueTime = time };
        Assert.Equal(time, PeppolMessageLevelResponse.Parse(response.Write()).IssueTime);

        var sender = new InvoiceResponseParty("0088", "1234567890128", "Buyer");
        var receiver = new InvoiceResponseParty("0088", "1234567890128", "Seller");
        var draft = new InvoiceResponseDraft("response-1", response.IssueDate, sender, receiver, "invoice-1", "AP")
        {
            DocumentTypeCode = "380",
            IssueTime = time
        };
        Assert.Equal(time, PeppolInvoiceResponse.Parse(PeppolInvoiceResponseWriter.Write(draft)).IssueTime);
    }
}
