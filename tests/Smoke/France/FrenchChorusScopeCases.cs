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
        var malformedBuyer = ublBuyer.Replace("</Invoice>", buyerWithSiret.Replace("12345678900001", "123ABC") + "</Invoice>");
        var malformedBuyerResult = FrenchChorusPro15Supplement.Check(Bytes(malformedBuyer), true);
        check(malformedBuyerResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error"),
            "Chorus Pro rejects a buyer identifier that is not a 14-digit SIRET");
        var duplicateBuyer = ublBuyer.Replace("</Invoice>", "<cac:AccountingCustomerParty><cac:Party/></cac:AccountingCustomerParty>" + buyerWithSiret + "</Invoice>");
        var mixedBuyer = ublBuyer.Replace("</Invoice>", buyerWithSiret.Replace(">12345678900001</cbc:ID>", "><cbc:ID>12345678900001</cbc:ID></cbc:ID>") + "</Invoice>");
        foreach (var input in new[] { duplicateBuyer, mixedBuyer })
        {
            var result = FrenchChorusPro15Supplement.Check(Bytes(input), null);
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "information") &&
                !result.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error"),
                "Ambiguous buyer or mixed private identifier does not produce a definite Chorus buyer-ID rejection");
        }
        var duplicateUblEndpoint = ublBuyer.Replace("</Invoice>",
            "<cac:AccountingCustomerParty><cac:Party><cbc:EndpointID>first</cbc:EndpointID><cbc:EndpointID>second</cbc:EndpointID></cac:Party></cac:AccountingCustomerParty></Invoice>");
        var duplicateCiiEndpoint = cii.Replace("</r:CrossIndustryInvoice>",
            "<r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:BuyerTradeParty><a:URIUniversalCommunication><a:URIID>first</a:URIID><a:URIID>second</a:URIID></a:URIUniversalCommunication></a:BuyerTradeParty></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>");
        foreach (var input in new[] { duplicateUblEndpoint, duplicateCiiEndpoint })
        {
            var result = FrenchChorusPro15Supplement.Check(Bytes(input), false);
            check(!result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-CPRO-54" && i.Severity == "information") &&
                !result.Issues.Any(i => i.Rule == "BR-FR-CPRO-54" && i.Severity == "error"),
                "Ambiguous endpoints cannot be associated with directory membership evidence");
        }
        var directory = new FrenchChorusDirectoryEvidence("12345678900001", true, false, false, new HashSet<string> { "SERVICE" });
        var boundInvoice = Bytes(ublBuyer);
        var boundHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(boundInvoice)).ToLowerInvariant();
        var chorusContext = new FrenchInvoice14ExternalEvidence(boundHash)
        { ChorusPro = new FrenchInvoice14ChorusEvidence(null, null, directory) };
        var missingBuyer = FrenchInvoice14Validator.CheckChorus(boundInvoice, boundHash, chorusContext);
        var mismatchedContext = FrenchInvoice14Validator.CheckChorus(boundInvoice, boundHash, chorusContext with { InputSha256 = new string('0', 64) });
        check(missingBuyer is not null && missingBuyer.Issues.Any(i => i.Rule == "BR-FR-CPRO-10" && i.Severity == "error") &&
            mismatchedContext is { Complete: false } && !mismatchedContext.Issues.Any(i => i.Severity == "error"),
            "French 1.4 composite applies explicitly selected Chorus checks only to the bound invoice");
        string ChorusBuyer(string service, string endpoint) => ublBuyer.Replace("</Invoice>",
            "<cac:AccountingCustomerParty><cac:Party><cbc:EndpointID>" + endpoint + "</cbc:EndpointID>" +
            "<cac:PartyIdentification><cbc:ID schemeID=\"0009\">12345678900001</cbc:ID></cac:PartyIdentification>" +
            (service.Length == 0 ? "" : "<cac:PartyIdentification><cbc:ID schemeID=\"0224\">" + service + "</cbc:ID></cac:PartyIdentification>") +
            "<cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">123456789</cbc:CompanyID></cac:PartyLegalEntity>" +
            "</cac:Party></cac:AccountingCustomerParty></Invoice>");
        const string endpoint = "123456789_12345678900001_SERVICE";
        var correctRouting = FrenchChorusPro15Supplement.Check(Bytes(ChorusBuyer("SERVICE", endpoint)), true, null, directory);
        var wrongService = FrenchChorusPro15Supplement.Check(Bytes(ChorusBuyer("UNKNOWN", endpoint)), true, null, directory);
        var wrongEndpoint = FrenchChorusPro15Supplement.Check(Bytes(ChorusBuyer("SERVICE", "123456789_12345678900001_OTHER")), true, null, directory);
        var needsOrder = FrenchChorusPro15Supplement.Check(Bytes(ChorusBuyer("SERVICE", endpoint)), true, null, directory with { RequiresPurchaseOrder = true });
        check(!correctRouting.Issues.Any(i => i.Rule is "BR-FR-CPRO-11" or "BR-FR-CPRO-53" or "BR-FR-CPRO-55" or "BR-FR-CPRO-56" or "BR-FR-CPRO-57") &&
            wrongService.Issues.Any(i => i.Rule == "BR-FR-CPRO-11" && i.Severity == "error") &&
            wrongEndpoint.Issues.Any(i => i.Rule == "BR-FR-CPRO-53" && i.Severity == "error") &&
            needsOrder.Issues.Any(i => i.Rule == "BR-FR-CPRO-12" && i.Severity == "error"),
            "Chorus Pro binds buyer service, endpoint and purchase-order requirements to the buyer");
        var buyerWithEndpoint = buyerWithSiret.Replace("<cac:Party>", "<cac:Party><cbc:EndpointID>123456789_12345678900001_SERVICE</cbc:EndpointID>");
        var wrongEndpointEvidence = directory with { BuyerEndpointMembership = new Dictionary<string, bool> { ["other"] = true } };
        var wrongEndpointResult = FrenchChorusPro15Supplement.Check(Bytes(ublBuyer.Replace("</Invoice>", buyerWithEndpoint + "</Invoice>")), true, null, wrongEndpointEvidence);
        check(!wrongEndpointResult.Complete && wrongEndpointResult.Issues.Any(i => i.Rule == "BR-FR-CPRO-54" && i.Severity == "information"),
            "Chorus Pro directory evidence for another endpoint does not establish buyer routing");
        var buyerWithService = buyerWithSiret.Replace("</cac:Party>", "<cac:PartyIdentification><cbc:ID schemeID=\"0224\">SERVICE</cbc:ID></cac:PartyIdentification></cac:Party>");
        var noServiceList = directory with { RequiresPurchaseOrder = true, AllowedServiceCodes = null! };
        var independentOrder = FrenchChorusPro15Supplement.Check(Bytes(ublBuyer.Replace("</Invoice>", buyerWithService + "</Invoice>")), true, null, noServiceList);
        check(!independentOrder.Complete && independentOrder.Issues.Any(i => i.Rule == "BR-FR-CPRO-11" && i.Severity == "information") &&
            independentOrder.Issues.Any(i => i.Rule == "BR-FR-CPRO-12" && i.Severity == "error"),
            "Missing service-directory entries do not hide an independent required purchase order");
        var twoBuyers = ublBuyer.Replace("</Invoice>", buyerWithSiret + "<cac:AccountingCustomerParty><cac:Party/></cac:AccountingCustomerParty></Invoice>");
        var ambiguousDirectory = FrenchChorusPro15Supplement.Check(Bytes(twoBuyers), true, null, directory);
        check(!ambiguousDirectory.Complete && !ambiguousDirectory.Issues.Any(i => i.Rule == "BR-FR-CPRO-11" && i.Severity == "error"),
            "Buyer-specific directory requirements cannot be bound to an ambiguous buyer");
        var ignoredParties = new[]
        {
            ublBuyer.Replace("</Invoice>", "<cac:AccountingCustomerParty><cac:Party><cac:AgentParty/></cac:Party></cac:AccountingCustomerParty></Invoice>"),
            ublBuyer.Replace("</Invoice>", "<cac:AccountingCustomerParty><cac:Party><cac:ServiceProviderParty><cac:Party/></cac:ServiceProviderParty></cac:Party></cac:AccountingCustomerParty></Invoice>"),
            cii.Replace("</r:CrossIndustryInvoice>", "<r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeAgreement><a:BuyerAgentTradeParty/></a:ApplicableHeaderTradeAgreement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>"),
            cii.Replace("</r:CrossIndustryInvoice>", "<r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceeTradeParty/></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>")
        };
        foreach (var input in ignoredParties)
        {
            var result = FrenchChorusPro15Supplement.Check(Bytes(input), null);
            check(result.Issues.Any(i => i.Rule == "BR-FR-CPRO-16" && i.Severity == "information") &&
                !result.Issues.Any(i => i.Rule == "BR-FR-CPRO-16" && i.Severity == "error"),
                "Chorus ignored third parties produce information rather than a rejection");
        }
        var ambiguousS3 = twoBuyers.Replace("</Invoice>", "<cbc:ProfileID>S3</cbc:ProfileID></Invoice>");
        var publicEvidence = directory with { BuyerIsPublic = false };
        var s3Result = FrenchChorusPro15Supplement.Check(Bytes(ambiguousS3), true, null, publicEvidence);
        check(s3Result.Issues.Any(i => i.Rule == "BR-FR-CPRO-23" && i.Severity == "information") &&
            !s3Result.Issues.Any(i => i.Rule == "BR-FR-CPRO-23" && i.Severity == "error"),
            "S3 buyer status evidence is not applied to an ambiguous buyer");
    }
}
