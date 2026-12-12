using Peppol.Client;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public class PeppolXRechnungTests
{
    [Theory]
    [InlineData("Invoice")]
    [InlineData("CreditNote")]
    public void IdentifiesBothExactUblCapabilities(string syntax)
    {
        const string profile = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
        var type = $"urn:oasis:names:specification:ubl:schema:xsd:{syntax}-2::{syntax}##{profile}::2.1";
        var capability = new Capability(type, "urn:example:process");
        Assert.True(PeppolXRechnungValidation.Applies(capability));
        Assert.False(PeppolXRechnungValidation.Applies(capability with { DocumentType = type + "-other" }));
    }
}
