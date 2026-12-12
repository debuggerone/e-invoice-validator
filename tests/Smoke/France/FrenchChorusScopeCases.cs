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
        foreach (var typeFields in new[] { "", "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:InvoiceTypeCode>389</cbc:InvoiceTypeCode>", "<cbc:InvoiceTypeCode><cbc:ID>389</cbc:ID></cbc:InvoiceTypeCode>" })
        {
            var input = ubl.Replace("</Invoice>", typeFields + "</Invoice>");
            var result = FrenchChorusPro15Supplement.Check(Bytes(input), null);
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error") &&
                !result.Issues.Any(i => i.Rule == "BR-FR-CPRO-51" && i.Severity == "error"),
                "Ambiguous invoice type leaves type-dependent checks incomplete while preserving independent Chorus findings");
        }
        var ambiguousCiiType = cii.Replace("</r:ExchangedDocument>", "<a:TypeCode>380</a:TypeCode><a:TypeCode>389</a:TypeCode></r:ExchangedDocument>");
        var ciiTypeResult = FrenchChorusPro15Supplement.Check(Bytes(ambiguousCiiType), null);
        check(!ciiTypeResult.Complete && ciiTypeResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error") &&
            !ciiTypeResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-51" && i.Severity == "error"),
            "Ambiguous CII invoice type preserves independent Chorus findings");
        var duplicateCiiDocument = cii.Replace("</r:ExchangedDocument>", "<a:TypeCode>389</a:TypeCode></r:ExchangedDocument><r:ExchangedDocument><a:TypeCode>380</a:TypeCode></r:ExchangedDocument>");
        var duplicateCiiResult = FrenchChorusPro15Supplement.Check(Bytes(duplicateCiiDocument), null);
        check(!duplicateCiiResult.Complete && duplicateCiiResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error") &&
            !duplicateCiiResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-51" && i.Severity == "error"),
            "Duplicate CII document headers do not establish an invoice type");
        var ublBuyer = ubl.Replace("xmlns:cbc=", "xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=");
        var buyerWithSiret = "<cac:AccountingCustomerParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900001</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingCustomerParty>";
        var duplicateBuyer = ublBuyer.Replace("</Invoice>", "<cac:AccountingCustomerParty><cac:Party/></cac:AccountingCustomerParty>" + buyerWithSiret + "</Invoice>");
        var mixedBuyer = ublBuyer.Replace("</Invoice>", buyerWithSiret.Replace(">12345678900001</cbc:ID>", "><cbc:ID>12345678900001</cbc:ID></cbc:ID>") + "</Invoice>");
        foreach (var input in new[] { duplicateBuyer, mixedBuyer })
        {
            var result = FrenchChorusPro15Supplement.Check(Bytes(input), null);
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "information") &&
                !result.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error"),
                "Ambiguous buyer or mixed private identifier does not produce a definite Chorus buyer-ID rejection");
        }
    }
}
