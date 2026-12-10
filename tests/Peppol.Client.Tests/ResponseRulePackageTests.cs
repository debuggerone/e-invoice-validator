// Checks invoice responses against the pinned response rules.

using System.Text;
using System.Xml.Linq;
using Peppol.Client;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class ResponseRulePackageTests
{
    [Fact]
    public void OfficialInvoiceResponseAndMissingDocumentTypeUsePinnedRules()
    {
        var directory = Environment.GetEnvironmentVariable("PEPPOL_RESPONSE_RULE_PACKAGE");
        var upstream = Environment.GetEnvironmentVariable("PEPPOL_RESPONSE_UPSTREAM_ROOT");
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(upstream))
            return;
        var input = File.ReadAllBytes(Path.Combine(upstream, "rules", "examples", "Invoice reponse use cases", "T111-uc003-Invoice is accepted.xml"));
        var rules = new PeppolResponseRules(directory);
        var service = new PeppolResponseService(rules);
        var response = service.ReadInvoiceResponse(input);
        Assert.True(response.Validation.IsValid);
        var xml = XDocument.Parse(Encoding.UTF8.GetString(input));
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        xml.Descendants(cbc + "DocumentTypeCode").Single().Remove();
        Assert.False(rules.ValidateInvoiceResponse(Encoding.UTF8.GetBytes(xml.ToString())).IsValid);
    }
}
