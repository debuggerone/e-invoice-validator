using System.Text;
using System.Xml.Linq;
using Peppol.Client;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public class PeppolSelfBillingTests
{
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly Participant Buyer = new("iso6523-actorid-upis", "0002:buyer");
    private static readonly Participant Seller = new("iso6523-actorid-upis", "0088:seller");

    [Fact]
    public void RegistrationCapabilitiesUseExactDocumentAndProcessIdentifiers()
    {
        Assert.Equal(new Capability(PeppolSelfBillingProfile.InvoiceDocumentType, PeppolSelfBillingProfile.ProcessId), PeppolSelfBillingProfile.InvoiceCapability);
        Assert.Equal(new Capability(PeppolSelfBillingProfile.CreditNoteDocumentType, PeppolSelfBillingProfile.ProcessId), PeppolSelfBillingProfile.CreditNoteCapability);
        Assert.NotEqual(PeppolSelfBillingProfile.InvoiceCapability, PeppolSelfBillingProfile.CreditNoteCapability);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutesBuyerToSellerAndBindsDocumentType(bool credit)
    {
        var name = credit ? "CreditNote" : "Invoice";
        var xml = $"""
            <{name} xmlns="urn:oasis:names:specification:ubl:schema:xsd:{name}-2" xmlns:cac="{Cac}" xmlns:cbc="{Cbc}">
            <cac:AccountingSupplierParty><cac:Party><cbc:EndpointID schemeID="0088">seller</cbc:EndpointID></cac:Party></cac:AccountingSupplierParty>
            <cac:AccountingCustomerParty><cac:Party><cbc:EndpointID schemeID="0002">buyer</cbc:EndpointID></cac:Party></cac:AccountingCustomerParty>
            </{name}>
            """;
        var capability = new Capability(credit ? PeppolSelfBillingProfile.CreditNoteDocumentType : PeppolSelfBillingProfile.InvoiceDocumentType, PeppolSelfBillingProfile.ProcessId);
        var message = new Message("id", Buyer, Seller, capability, Encoding.UTF8.GetBytes(xml));
        PeppolSelfBillingProfile.ValidateRouting(message);
        Assert.Throws<InvalidDataException>(() => PeppolSelfBillingProfile.ValidateRouting(message with { Sender = Seller, Receiver = Buyer }));
        Assert.Throws<InvalidDataException>(() => PeppolSelfBillingProfile.ValidateRouting(message with { Capability = capability with { DocumentType = credit ? PeppolSelfBillingProfile.InvoiceDocumentType : PeppolSelfBillingProfile.CreditNoteDocumentType } }));
        Assert.Throws<ArgumentException>(() => PeppolSelfBillingProfile.ValidateRouting(message with { Capability = capability with { Process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0" } }));
    }

    [Fact]
    public void OfficialPackageReplayWhenConfigured()
    {
        var package = Environment.GetEnvironmentVariable("SELF_BILLING_PACKAGE");
        var examples = Environment.GetEnvironmentVariable("SELF_BILLING_EXAMPLES");
        if (package is null || examples is null) return;
        var validator = new PeppolSelfBillingValidation(package);
        foreach (var (filename, type) in new[] { ("SB-base-example.xml", PeppolSelfBillingProfile.InvoiceDocumentType), ("SB-base-creditnote-correction.xml", PeppolSelfBillingProfile.CreditNoteDocumentType) })
        {
            var xml = File.ReadAllBytes(Path.Combine(examples, filename));
            var doc = XDocument.Parse(Encoding.UTF8.GetString(xml));
            Participant Party(string name)
            {
                var endpoint = doc.Root!.Element(Cac + name)!.Element(Cac + "Party")!.Element(Cbc + "EndpointID")!;
                return new("iso6523-actorid-upis", (string)endpoint.Attribute("schemeID")! + ":" + endpoint.Value.Trim());
            }
            var message = new Message("id", Party("AccountingCustomerParty"), Party("AccountingSupplierParty"), new(type, PeppolSelfBillingProfile.ProcessId), xml);
            var result = validator.Validate(message);
            Assert.True(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Rule + ": " + i.Message)));
            // Force a profile-specific fatal rule while leaving the XML schema valid.
            var code = doc.Root!.Element(Cbc + (type == PeppolSelfBillingProfile.InvoiceDocumentType ? "InvoiceTypeCode" : "CreditNoteTypeCode"))!;
            code.Value = type == PeppolSelfBillingProfile.InvoiceDocumentType ? "380" : "381";
            var rejected = validator.Validate(message with { Payload = Encoding.UTF8.GetBytes(doc.ToString()) });
            Assert.True(rejected.Complete, string.Join("; ", rejected.Issues.Select(i => i.Message)));
            Assert.False(rejected.IsValid);
            Assert.Contains(rejected.Issues, i => i.Rule == (type == PeppolSelfBillingProfile.InvoiceDocumentType ? "PEPPOL-EN16931-P0100" : "PEPPOL-EN16931-P0101"));
        }
    }
}
