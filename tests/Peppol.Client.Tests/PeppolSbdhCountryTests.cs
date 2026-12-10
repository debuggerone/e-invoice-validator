// Checks sender country in the SBDH business scope and rejects unknown countries.

using System.Xml.Linq;
using Peppol.Core;
using Xunit;

namespace Peppol.Client.Tests;

public sealed class PeppolSbdhCountryTests
{
    private static readonly Message Invoice = new("id@sender", new("iso6523-actorid-upis", "0088:1234"),
        new("iso6523-actorid-upis", "0088:5678"), new("urn:invoice::Invoice##profile::2.1", "urn:process"),
        "<Invoice xmlns='urn:invoice'/>"u8.ToArray());

    [Theory]
    [InlineData("DE")]
    [InlineData("XK")]
    [InlineData("1A")]
    public void WrapsCountryInTheBusinessScope(string country)
    {
        var xml = PeppolSbdh.Wrap(Invoice with
        {
            SenderCountry = country
        }, DateTimeOffset.UtcNow);
        using var stream = new MemoryStream(xml);
        var document = XDocument.Load(stream);
        XNamespace s = "http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader";
        var scope = Assert.Single(document.Descendants(s + "Scope"), x => (string?)x.Element(s + "Type") == "COUNTRY_C1");
        Assert.Equal(country, (string?)scope.Element(s + "InstanceIdentifier"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("de")]
    [InlineData("XX")]
    public void RejectsUnknownCountry(string? country) =>
        Assert.Throws<ArgumentException>(() => PeppolSbdh.Wrap(Invoice, DateTimeOffset.UtcNow, country));
}
