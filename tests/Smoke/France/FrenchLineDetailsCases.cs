// Regression cases for invoice line periods and item identifier schemes.

using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLineDetailsCases
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        foreach (var syntax in new[] { "cii", "invoice", "credit" })
        foreach (var profile in syntax == "cii" ? new[] { En, Basic, Ctc, Fx } : new[] { En, Ctc })
        {
            foreach (var (start, end) in new[] { ("2026-01-01", "2026-01-31"), ("2026-01-01", "2026-01-01"), ("2026-01-01", (string?)null), (null, "2026-01-31") })
            {
                var result = Check(Document(syntax, profile, Period(syntax, start, end), Identifiers(syntax, true)));
                check(result.Complete && result.Issues.Count == 0, "Valid line period and item schemes");
            }
            var empty = Check(Document(syntax, profile, Period(syntax, null, null), ""));
            check(empty.Complete && Has(empty, "BR-CO-20"), "An empty line period is rejected");
            var reversed = Check(Document(syntax, profile, Period(syntax, "2026-02-01", "2026-01-31"), ""));
            check(reversed.Complete && Has(reversed, "BR-30"), "A reversed line period is rejected");
            var missing = Check(Document(syntax, profile, "", Identifiers(syntax, false)));
            check(missing.Complete && Has(missing, "BR-64") && Has(missing, "BR-65"), "Both missing item schemes are reported");
            var noOptional = Check(Document(syntax, profile, "", ""));
            check(noOptional.Complete && noOptional.Issues.Count == 0, "Optional line period and identifiers may be absent");
            var badDate = Check(Document(syntax, profile, Period(syntax, "2026-02-30", "2026-01-01"), ""));
            check(!badDate.Complete && !Has(badDate, "BR-30"), "Malformed dates do not establish date order");
            var duplicateDate = Check(Document(syntax, profile, Period(syntax, "2026-01-01", "2026-01-31", duplicateStart: true), ""));
            check(!duplicateDate.Complete && !Has(duplicateDate, "BR-30"), "Duplicate dates are not silently selected");
        }
        var input = Document("invoice", En, Period("invoice", "2026-02-30", "2026-01-01"), Identifiers("invoice", false));
        var mixed = Check(input);
        check(!mixed.Complete && Has(mixed, "BR-64") && Has(mixed, "BR-65"), "Independent item scheme failures survive an ambiguous period");
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(input), false, null);
        check(combined.Outcome == "rejected" && combined.Issues.Any(i => i.Rule == "BR-64"), "The composite retains an independent scheme violation");
        check(!Check(Document("invoice", "unknown", Period("invoice", null, null), "")).Complete, "Unknown profile remains incomplete");
        var otherScope = Document("invoice", En, "", "").Replace("<cac:InvoiceLine>", "<cac:InvoicePeriod/><cac:InvoiceLine>");
        check(Check(otherScope).Issues.Count == 0, "Header periods are outside the line period rules");
        var badFormat = Document("cii", En, Period("cii", "2026-01-01", "2026-01-31"), "").Replace("format=\"102\"", "format=\"204\"");
        check(!Check(badFormat).Complete, "Unsupported CII date formats remain incomplete");
        var appliedPrice = "<ram:NetPriceProductTradePrice><ram:ChargeAmount>10</ram:ChargeAmount></ram:NetPriceProductTradePrice>";
        var typedPrice = "<ram:NetPriceProductTradePrice><ram:TypeCode>AAK</ram:TypeCode><ram:ChargeAmount>12</ram:ChargeAmount></ram:NetPriceProductTradePrice>";
        var prices = Document("cii", Fx, "", "").Replace("<ram:SpecifiedLineTradeSettlement>", "<ram:SpecifiedLineTradeAgreement>" + appliedPrice + typedPrice + "</ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeSettlement>");
        FrenchInvoice15BusinessResult Cardinality(string xml) => FrenchInvoice15CardinalitySupplement.Check(Encoding.UTF8.GetBytes(xml));
        check(!Has(Cardinality(prices), "AFNOR-CARDINALITY-BT-146"), "A typed price does not duplicate the applied net price");
        check(Has(Cardinality(prices.Replace(appliedPrice, "")), "AFNOR-CARDINALITY-BT-146"), "A typed price cannot replace the applied price");
        check(Has(Cardinality(prices.Replace(appliedPrice, appliedPrice + appliedPrice)), "AFNOR-CARDINALITY-BT-146"), "Duplicate applied prices are rejected");
        check(Has(Cardinality(prices.Replace(appliedPrice, appliedPrice + appliedPrice)), "BR-FXEXT-14"), "Duplicate applied net price groups violate BR-FXEXT-14");
        var grossPrice = "<ram:GrossPriceProductTradePrice><ram:ChargeAmount>12</ram:ChargeAmount></ram:GrossPriceProductTradePrice>";
        var groupPrices = prices.Replace("<ram:SpecifiedLineTradeAgreement>", "<ram:AssociatedDocumentLineDocument><ram:LineStatusReasonCode>GROUP</ram:LineStatusReasonCode></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeAgreement>" + grossPrice + grossPrice);
        check(Has(Cardinality(groupPrices), "BR-FXEXT-13"), "A GROUP line cannot repeat its applied gross price");
        var typedGross = grossPrice.Replace("<ram:ChargeAmount>", "<ram:TypeCode>AAK</ram:TypeCode><ram:ChargeAmount>");
        check(!Has(Cardinality(groupPrices.Replace(grossPrice + grossPrice, grossPrice + typedGross)), "BR-FXEXT-13"), "A typed gross price is distinct from the applied gross price");
        var ambiguousPrice = Cardinality(prices.Replace("<ram:TypeCode>AAK</ram:TypeCode>", "<ram:TypeCode/>"));
        check(!ambiguousPrice.Complete && !Has(ambiguousPrice, "AFNOR-CARDINALITY-BT-146"), "An ambiguous price type is not selected as applied");
        var noBasicLine = Document("cii", Basic, "", "").Replace("<ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedTradeProduct></ram:SpecifiedTradeProduct><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>S</ram:CategoryCode></ram:ApplicableTradeTax></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem>", "");
        check(Has(Cardinality(noBasicLine), "AFNOR-CARDINALITY-BG-25") &&
            !Has(Cardinality(noBasicLine.Replace(Basic, "urn:factur-x.eu:1p0:basicwl")), "AFNOR-CARDINALITY-BG-25"),
            "Factur-X BASIC requires a line while BASIC-WL does not");
    }

    private static FrenchInvoice15BusinessResult Check(string xml) => FrenchInvoice15LineDetailsSupplement.Check(Encoding.UTF8.GetBytes(xml));
    private static bool Has(FrenchInvoice15BusinessResult result, string id) => result.Issues.Any(i => i.Rule == id);

    private static string Period(string syntax, string? start, string? end, bool duplicateStart = false)
    {
        string Date(string name, string? value)
        {
            if (value is null) return "";
            return syntax == "cii"
                ? "<ram:" + name + "DateTime><udt:DateTimeString format=\"102\">" + value.Replace("-", "") + "</udt:DateTimeString></ram:" + name + "DateTime>"
                : "<cbc:" + name + "Date>" + value + "</cbc:" + name + "Date>";
        }
        var contents = Date("Start", start) + (duplicateStart ? Date("Start", start) : "") + Date("End", end);
        return syntax == "cii" ? "<ram:BillingSpecifiedPeriod>" + contents + "</ram:BillingSpecifiedPeriod>" : "<cac:InvoicePeriod>" + contents + "</cac:InvoicePeriod>";
    }

    private static string Identifiers(string syntax, bool schemes)
    {
        var standard = schemes ? " schemeID=\"0160\"" : "";
        var classification = schemes ? " listID=\"STI\"" : "";
        return syntax == "cii"
            ? "<ram:GlobalID" + standard + ">123</ram:GlobalID><ram:DesignatedProductClassification><ram:ClassCode" + classification + ">123</ram:ClassCode></ram:DesignatedProductClassification>"
            : "<cac:StandardItemIdentification><cbc:ID" + standard + ">123</cbc:ID></cac:StandardItemIdentification><cac:CommodityClassification><cbc:ItemClassificationCode" + classification + ">123</cbc:ItemClassificationCode></cac:CommodityClassification>";
    }

    private static string Document(string syntax, string profile, string period, string identifiers)
    {
        if (syntax == "cii") return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedTradeProduct>" + identifiers + "</ram:SpecifiedTradeProduct><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>S</ram:CategoryCode></ram:ApplicableTradeTax>" + period + "</ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        var name = syntax == "credit" ? "CreditNote" : "Invoice";
        return "<" + name + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + name + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cac:" + name + "Line>" + period + "<cac:Item>" + identifiers + "<cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item></cac:" + name + "Line></" + name + ">";
    }
}
