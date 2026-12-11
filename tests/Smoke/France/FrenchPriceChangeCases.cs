// Regression cases for caller-classified Factur-X price changes.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchPriceChangeCases
{
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        string Price(string kind, string? type, string amount, string basis = "1", string unit = "C62") =>
            "<ram:" + kind + "PriceProductTradePrice>" + (type is null ? "" : "<ram:TypeCode>" + type + "</ram:TypeCode>") +
            "<ram:ChargeAmount>" + amount + "</ram:ChargeAmount><ram:BasisQuantity unitCode=\"" + unit + "\">" + basis + "</ram:BasisQuantity></ram:" + kind + "PriceProductTradePrice>";
        var prices = Price("Net", null, "2") + Price("Net", "AAK", "12") + Price("Net", "AAL", "10") +
                     Price("Gross", null, "3") + Price("Gross", "AAK", "15") + Price("Gross", "AAL", "12");
        var xml = Document(prices);
        FrenchInvoice15PriceChangeEvidence Evidence(string document, bool classification = true) =>
            new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document))), new Dictionary<string, bool> { ["L1"] = classification });
        FrenchInvoice15BusinessResult Check(string document, FrenchInvoice15PriceChangeEvidence? evidence = null) =>
            FrenchInvoice15PriceChangeSupplement.Check(Encoding.UTF8.GetBytes(document), evidence ?? Evidence(document));
        bool Has(FrenchInvoice15BusinessResult result) => result.Issues.Any(i => i.Rule == "BR-FXEXT-15");
        var good = Check(xml);
        var badNetXml = Document(prices.Replace(Price("Net", null, "2"), Price("Net", null, "2.01")));
        var badGrossXml = Document(prices.Replace(Price("Gross", "AAK", "15"), Price("Gross", "AAK", "16")));
        var badBasis = Document(prices.Replace(Price("Net", "AAL", "10"), Price("Net", "AAL", "10", "2")));
        var badUnit = Document(prices.Replace(Price("Gross", "AAL", "12"), Price("Gross", "AAL", "12", "1", "KGM")));
        check(good.Complete && !Has(good) && Has(Check(badNetXml)) && Has(Check(badGrossXml)) && Has(Check(badBasis)) && Has(Check(badUnit)),
            "Factur-X price differences and their bases are checked independently for net and gross prices");
        var missingBase = Document(prices.Replace("<ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity>", ""));
        var duplicate = Document(prices + Price("Net", "AAK", "12"));
        var partialGross = Document(prices.Replace(Price("Gross", "AAL", "12"), ""));
        var notDifference = Check(badNetXml, Evidence(badNetXml, false));
        var noClassification = new FrenchInvoice15PriceChangeEvidence(Evidence(xml).InputSha256, new Dictionary<string, bool>());
        var wrongLine = new FrenchInvoice15PriceChangeEvidence(Evidence(xml).InputSha256, new Dictionary<string, bool> { ["other"] = true });
        check(!Check(missingBase).Complete && !Check(duplicate).Complete && !Check(partialGross).Complete &&
            notDifference.Complete && !Has(notDifference) && !Check(badNetXml, Evidence(xml)).Complete &&
            Check(xml, noClassification).Complete && !Check(xml, wrongLine).Complete &&
            FrenchInvoice15PriceChangeSupplement.Check(Encoding.UTF8.GetBytes(xml), null).Complete &&
            !FrenchInvoice15PriceChangeSupplement.Check(Encoding.UTF8.GetBytes(badNetXml), null).Complete,
            "Source-consistent price differences need no classification; mismatches and ambiguous bases remain incomplete");
        var baseOne = new FrenchInvoice15ExternalPriceBase("1", "C62");
        var bases = new FrenchInvoice15PriceChangeBases(baseOne, baseOne, baseOne, baseOne, baseOne, baseOne);
        FrenchInvoice15PriceChangeEvidence WithBases(string document, FrenchInvoice15PriceChangeBases suppliedBases) =>
            Evidence(document) with { MissingBases = new Dictionary<string, FrenchInvoice15PriceChangeBases> { ["L1"] = suppliedBases } };
        var inferred = Check(missingBase, WithBases(missingBase, bases));
        var differingBase = Check(missingBase, WithBases(missingBase, bases with { NetOld = new("2", "C62") }));
        var missingOne = Check(missingBase, WithBases(missingBase, bases with { NetNew = null }));
        var invalidExternal = Check(missingBase, WithBases(missingBase, bases with { GrossNew = new("0", "C62") }));
        var conflictingEvidence = Check(xml, WithBases(xml, bases));
        check(inferred.Complete && !Has(inferred) && Has(differingBase) && !missingOne.Complete && !invalidExternal.Complete &&
            !conflictingEvidence.Complete && !Check(missingBase, WithBases(xml, bases)).Complete,
            "Omitted price bases require valid input-bound external facts and cannot override invoice bases");
        var inclusiveGroup = "<ram:IncludedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:GrandTotalAmount>2.40</ram:GrandTotalAmount></ram:IncludedTradeTax>";
        var inclusiveApplied = Price("Net", null, "2").Replace("</ram:ChargeAmount>", "</ram:ChargeAmount>" + inclusiveGroup);
        FrenchInvoice15BusinessResult CheckBasis(string document) => FrenchInvoice15PriceBasisSupplement.Check(Encoding.UTF8.GetBytes(document));
        var sharedBase = Document(inclusiveApplied + Price("Net", "AAK", "12"));
        var noBasis = sharedBase.Replace("<ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity>", "");
        var typedInclusive = Document(inclusiveApplied + Price("Net", "AAK", "12").Replace("</ram:ChargeAmount>", "</ram:ChargeAmount>" + inclusiveGroup));
        var onlyTypedInclusive = Document(Price("Net", "AAK", "12").Replace("</ram:ChargeAmount>", "</ram:ChargeAmount>" + inclusiveGroup));
        var duplicateApplied = Document(inclusiveApplied + Price("Net", null, "3"));
        var duplicateVat = Document(inclusiveApplied.Replace(inclusiveGroup, inclusiveGroup + inclusiveGroup));
        var invalidBasis = Document(inclusiveApplied.Replace("unitCode=\"C62\"", "unitCode=\"\""));
        check(CheckBasis(sharedBase).Complete && CheckBasis(noBasis).Complete && CheckBasis(typedInclusive).Complete && !CheckBasis(onlyTypedInclusive).Complete &&
            !CheckBasis(duplicateApplied).Complete && !CheckBasis(duplicateVat).Complete && !CheckBasis(invalidBasis).Complete,
            "The applied CII basis is checked independently of typed prices; missing or ambiguous applied groups remain incomplete");
        var absentEvidenceComposite = composite.CheckInvoice(Encoding.UTF8.GetBytes(badNetXml), false, null);
        check(!FrenchInvoice15PriceChangeSupplement.Check(Encoding.UTF8.GetBytes(badNetXml), null).Complete &&
            !absentEvidenceComposite.Issues.Any(i => i.Rule == "BR-FXEXT-15"),
            "The composite does not assert an unknown price-change classification");
        var mixed = Document(prices.Replace(Price("Net", null, "2"), Price("Net", null, "4"))
            .Replace(Price("Gross", "AAL", "12"), ""));
        var result = Check(mixed);
        var context = new FrenchInvoiceContext15Evidence(null, null, null) { PriceChangeLines = Evidence(mixed) };
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(mixed), false, null, context: context);
        check(!result.Complete && Has(result) && combined.Issues.Any(i => i.Rule == "BR-FXEXT-15" && i.Severity == "information"),
            "An established net-price finding survives an incomplete gross comparison in the composite");
    }

    private static string Document(string prices) =>
        "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>L1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeAgreement>" + prices + "</ram:SpecifiedLineTradeAgreement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
}
