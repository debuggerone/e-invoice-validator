using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchChorusScopeCases
{
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        var ubl = "<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:Note>#ADN#B2G</cbc:Note></Invoice>";
        var cii = "<r:CrossIndustryInvoice xmlns:r=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:a=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><r:ExchangedDocument><a:IncludedNote><a:Content>B2G</a:Content><a:SubjectCode>ADN</a:SubjectCode></a:IncludedNote></r:ExchangedDocument></r:CrossIndustryInvoice>";
        foreach (var invoice in new[] { ubl, cii })
        {
            check(FrenchChorusScope15.IsB2gIndicated(Bytes(invoice)) == true && composite.CheckInvoice(Bytes(invoice), false, null).Issues.Any(i => i.Rule == "BR-FR-CPRO-10"), "ADN/B2G notes activate Chorus Pro in the composite");
            check(FrenchChorusScope15.IsB2gIndicated(Bytes(invoice.Replace("B2G", "B2B"))) == false, "Other ADN content does not establish B2G");
        }
        var ambiguous = cii.Replace("<a:SubjectCode>ADN</a:SubjectCode>", "<a:SubjectCode>ADN</a:SubjectCode><a:SubjectCode>AAI</a:SubjectCode>");
        check(FrenchChorusScope15.IsB2gIndicated(Bytes(ambiguous)) is null && composite.CheckInvoice(Bytes(ambiguous), false, null).Issues.Any(i => i.Message.Contains("applicability", StringComparison.Ordinal)), "Ambiguous note subject leaves Chorus applicability incomplete");
        check(composite.CheckInvoice(Bytes(ubl.Replace("B2G", "B2B")), false, null, addressedToChorusPro: true).Issues.Any(i => i.Rule == "BR-FR-CPRO-10"), "External processing context still activates Chorus Pro");
    }
}
