// Regression cases for externally supplied effective-price facts.

using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchEffectivePriceCases
{
    internal static void Run(Action<bool, string> check)
    {
        FrenchInvoice15EffectivePriceEvidence Evidence(string xml, FrenchInvoice15EffectivePriceLine facts) =>
            new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xml))), "EUR", new Dictionary<string, FrenchInvoice15EffectivePriceLine> { ["L1"] = facts });
        FrenchInvoice15BusinessResult Check(string xml, FrenchInvoice15EffectivePriceEvidence? evidence) =>
            FrenchInvoice15EffectivePriceSupplement.Check(Encoding.UTF8.GetBytes(xml), evidence);
        var xml = Document("2", "3.00");
        var facts = new FrenchInvoice15EffectivePriceLine(true, "1.5", "1", "C62");
        check(Check(xml, Evidence(xml, facts)).Complete && Check(xml, null).Complete &&
            !Check(xml, Evidence(xml, facts with { Price = "1.4" })).Complete &&
            !Check(xml, Evidence(xml, facts with { BaseUnitCode = "KGM" })).Complete &&
            !Check(xml, Evidence(xml, facts with { BaseQuantity = "0" })).Complete,
            "Source-absent effective prices are optional, and supplied facts require matching units and a positive base");
        var sourceGroup = "<ram:SpecifiedLineTradeAgreement><ram:EffectiveNetProductTradePrice><ram:ChargeAmount>1.5</ram:ChargeAmount><ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity></ram:EffectiveNetProductTradePrice></ram:SpecifiedLineTradeAgreement>";
        var mappedXml = xml.Replace("<ram:SpecifiedLineTradeDelivery>", sourceGroup + "<ram:SpecifiedLineTradeDelivery>");
        var extractedPrice = French15ExtendedReader.Read(Encoding.UTF8.GetBytes(mappedXml)).Lines.Single().EffectiveNetPrices.Single();
        check(extractedPrice.Amounts.Single().Value == "1.5" && extractedPrice.Bases.Single().Value == "1" && extractedPrice.Bases.Single().UnitCode == "C62",
            "The selected CII reader exposes mapped effective-price values without rounding");
        var mismatchedSource = mappedXml.Replace("<ram:ChargeAmount>1.5</ram:ChargeAmount>", "<ram:ChargeAmount>1.4</ram:ChargeAmount>");
        var duplicateSource = mappedXml.Replace("</ram:EffectiveNetProductTradePrice>", "</ram:EffectiveNetProductTradePrice><ram:EffectiveNetProductTradePrice><ram:ChargeAmount>1.5</ram:ChargeAmount></ram:EffectiveNetProductTradePrice>");
        var noSourceBasis = mappedXml.Replace("<ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity>", "");
        check(Check(mappedXml, null).Complete && !Check(mismatchedSource, null).Complete && !Check(duplicateSource, null).Complete &&
            Check(noSourceBasis, null).Complete && Check(mappedXml, Evidence(mappedXml, facts)).Complete &&
            !Check(mappedXml, Evidence(mappedXml, facts with { Price = "1.4" })).Complete &&
            !Check(mappedXml, Evidence(mappedXml, new FrenchInvoice15EffectivePriceLine(false, null, null, null))).Complete,
            "Mapped CII effective prices and bases are checked directly and cannot be contradicted by caller facts");
        var stale = Document("3", "3.00");
        var absent = new FrenchInvoice15EffectivePriceLine(false, null, null, null);
        check(!Check(stale, Evidence(xml, facts)).Complete && Check(xml, Evidence(xml, absent)).Complete &&
            !Check(xml, Evidence(xml, absent with { Price = "1" })).Complete &&
            !Check(xml, Evidence(xml, facts) with { CurrencyCode = "USD" }).Complete,
            "Effective-price evidence is bound to the document and currency and cannot contain contradictory absence facts");
        var positive = Document("1", "1.01");
        var negative = Document("-1", "-1.01");
        var midpoint = new FrenchInvoice15EffectivePriceLine(true, "1.005", "1", "C62");
        var rounded = Check(positive, Evidence(positive, midpoint));
        var roundedNegative = Check(negative, Evidence(negative, midpoint));
        var mismatch = Check(Document("1", "1.00"), Evidence(Document("1", "1.00"), midpoint));
        check(rounded.Complete && roundedNegative.Complete && !mismatch.Complete &&
            mismatch.Issues.All(i => i.Severity == "information"),
            "Effective-price matches apply midpoint rounding and discrepancies remain undecided without a tolerance");
    }

    private static string Document(string quantity, string amount) =>
        "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>L1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode=\"C62\">" + quantity + "</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement><ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>" + amount + "</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
}
