// Regression cases for the extended EUR line calculation recommendation.

using System.Text;
using System.Security.Cryptography;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLineCalculationCases
{
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        foreach (var syntax in new[] { "cii", "invoice", "credit" })
        foreach (var profile in syntax == "cii" ? new[] { Ctc, Fx } : new[] { Ctc })
        {
            var good = Document(syntax, profile, "10.00");
            var valid = Check(good);
            check(valid.Complete && valid.Issues.Count == 0, "Exact line calculation succeeds");
            var boundary = Check(Document(syntax, profile, "10.02"));
            check(boundary.Complete && boundary.Issues.Count == 0, "The two-cent boundary is included");
            var bad = Check(Document(syntax, profile, "10.03"));
            check(bad.Complete && bad.Issues.Any(i => i.Severity == "warning" && i.Rule == (profile == Ctc ? "BR-FREXT-CO-32" : "BR-FXEXT-CO-32")), "An excessive difference is a warning");
            var input = Document(syntax, profile, "8.00", charge: "1.00", allowance: "3.00");
            check(Check(input).Complete && Check(input).Issues.Count == 0, "Charges and allowances use their respective signs");
            var negative = Document(syntax, profile, "-10.00", quantity: "-2");
            check(Check(negative).Complete && Check(negative).Issues.Count == 0, "Negative quantities are included in the calculation");
            var fractional = Document(syntax, profile, "3.33", quantity: "2", basis: "3");
            check(Check(fractional).Complete && Check(fractional).Issues.Count == 0, "Fractional division is compared without intermediate rounding");
            var absentBase = syntax == "cii" ? good.Replace("<ram:BasisQuantity unitCode=\"C62\">1</ram:BasisQuantity>", "") : good.Replace("<cbc:BaseQuantity unitCode=\"C62\">1</cbc:BaseQuantity>", "");
            check(Check(absentBase).Complete && Check(absentBase).Issues.Count == 0, "An absent price basis defaults to one");
            var zeroBase = Check(Document(syntax, profile, "10.00", basis: "0"));
            check(!zeroBase.Complete && zeroBase.Issues.All(i => i.Severity != "warning"), "A zero price basis is incomplete");
            var foreign = Check(good.Replace(">EUR<", ">JPY<"));
            check(!foreign.Complete, "Currency precision is not inferred for other currencies");
            string WithCurrency(string xml, string currency) => xml.Replace(">EUR<", ">" + currency + "<").Replace("currencyID=\"EUR\"", "currencyID=\"" + currency + "\"");
            var yenPrecision = new FrenchInvoice15CurrencyPrecision("JPY", 0);
            var usdPrecision = new FrenchInvoice15CurrencyPrecision("USD", 2);
            var yenBoundary = FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(WithCurrency(Document(syntax, profile, "12.00"), "JPY")), yenPrecision);
            var yenBeyond = FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(WithCurrency(Document(syntax, profile, "12.01"), "JPY")), yenPrecision);
            var usdBeyond = FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(WithCurrency(Document(syntax, profile, "10.03"), "USD")), usdPrecision);
            check(yenBoundary.Complete && yenBoundary.Issues.Count == 0 && yenBeyond.Issues.Any(i => i.Severity == "warning") &&
                usdBeyond.Issues.Any(i => i.Severity == "warning"), "Currency-specific tolerance uses the bound minor-unit evidence");
            check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(WithCurrency(good, "JPY")), usdPrecision).Complete &&
                !FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(good), new("EUR", 0)).Complete &&
                !FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(WithCurrency(good, "JPY")), new("JPY", -1)).Complete,
                "Conflicting or invalid precision evidence is incomplete");
            var conflictingAmount = WithCurrency(good, "JPY").Replace("currencyID=\"JPY\"", "currencyID=\"USD\"");
            if (syntax != "cii") check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(conflictingAmount), yenPrecision).Complete,
                "Amount currency must match the invoice currency");
            var mixedUnit = Check(good.Replace("unitCode=\"C62\">2", "unitCode=\"KGM\">2"));
            check(!mixedUnit.Complete, "Mismatched quantity units are incomplete");
        }
        var warning = Document("invoice", Ctc, "10.03");
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(warning), false, null);
        check(combined.Issues.Any(i => i.Rule == "BR-FREXT-CO-32" && i.Severity == "warning"), "The composite retains the line calculation warning");
        var jpyWarning = Document("invoice", Ctc, "12.01").Replace(">EUR<", ">JPY<").Replace("currencyID=\"EUR\"", "currencyID=\"JPY\"");
        var jpyContext = new FrenchInvoiceContext15Evidence(null, null, null) { CurrencyPrecision = new("JPY", 0) };
        var jpyCombined = composite.CheckInvoice(Encoding.UTF8.GetBytes(jpyWarning), false, null, context: jpyContext);
        check(jpyCombined.Issues.Any(i => i.Rule == "BR-FREXT-CO-32" && i.Severity == "warning"), "The composite passes precision evidence to line calculations");
        const string sourceHash = "0000000000000000000000000000000000000000000000000000000000000000";
        var descriptor = Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"standard\":\"afnor-xp-z12-012-currency-precision\",\"version\":\"1.5\",\"sourceArchiveSha256\":\"" + sourceHash + "\",\"validFrom\":\"2026-11-15\",\"validUntilExclusive\":\"2027-05-15\",\"minorUnits\":{\"JPY\":0,\"USD\":2}} ");
        var table = FrenchInvoice15CurrencyPrecisionTable.Load(descriptor, Convert.ToHexString(SHA256.HashData(descriptor)));
        var date = new DateOnly(2026, 11, 15);
        var tableResult = FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, table, date);
        check(tableResult.Complete && tableResult.Issues.Any(i => i.Rule == "BR-FREXT-CO-32"), "Authenticated precision data supplies non-EUR tolerance");
        check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), new("JPY", 2), table, date).Complete,
            "Conflicting explicit precision and authenticated data are incomplete");
        check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, table, null).Complete &&
            !FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, table, new DateOnly(2026, 11, 14)).Complete &&
            FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, table, new DateOnly(2027, 5, 14)).Complete &&
            !FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, table, new DateOnly(2027, 5, 15)).Complete,
            "Precision applicability uses an inclusive start and exclusive end");
        var tableContext = new FrenchInvoiceContext15Evidence(null, date, null) { CurrencyPrecisionTable = table };
        var tableCombined = composite.CheckInvoice(Encoding.UTF8.GetBytes(jpyWarning), false, null, context: tableContext);
        check(tableCombined.CurrencyPrecisionDescriptorSha256 == table.DescriptorSha256 && tableCombined.Issues.Any(i => i.Rule == "BR-FREXT-CO-32"),
            "The composite reports its currency precision descriptor identity");
        var conflictingBusinessDate = new FrenchBusinessContext15Evidence(new DateOnly(2027, 5, 15), null, false, false,
            null, null, null, null, false, false, false, false, []);
        var conflictingDates = composite.CheckInvoice(Encoding.UTF8.GetBytes(jpyWarning), false, null, context: tableContext, businessContext: conflictingBusinessDate);
        check(!conflictingDates.Issues.Any(i => i.Rule == "BR-FREXT-CO-32") &&
            conflictingDates.Issues.Any(i => i.Message.Contains("dates conflict for currency precision", StringComparison.Ordinal)),
            "Conflicting validation dates do not select a precision table interval");
        var unrelatedLists = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"standard\":\"afnor-xp-z12-012\",\"version\":\"1.5\",\"sourceArchiveSha256\":\"" + new string('1', 64) + "\",\"lists\":{\"currency\":[\"JPY\"]}}");
        var lists = French15CodeLists.Load(unrelatedLists, Convert.ToHexString(SHA256.HashData(unrelatedLists)));
        var mismatchedSource = composite.CheckInvoice(Encoding.UTF8.GetBytes(jpyWarning), false, null, codeLists: lists, context: tableContext);
        check(!mismatchedSource.Issues.Any(i => i.Rule == "BR-FREXT-CO-32") &&
            mismatchedSource.Issues.Any(i => i.Message.Contains("source identities do not match", StringComparison.Ordinal)),
            "The composite does not mix currency precision and code lists from different source archives");
        var unknownCurrency = jpyWarning.Replace(">JPY<", ">XXX<").Replace("currencyID=\"JPY\"", "currencyID=\"XXX\"");
        check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(unknownCurrency), null, table, date).Complete,
            "Currencies absent from the precision table remain incomplete");
        var legacy = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(descriptor).Replace("\"schemaVersion\":2", "\"schemaVersion\":1")
            .Replace("\"validFrom\":\"2026-11-15\",\"validUntilExclusive\":\"2027-05-15\",", ""));
        var undated = FrenchInvoice15CurrencyPrecisionTable.Load(legacy, Convert.ToHexString(SHA256.HashData(legacy)));
        check(!FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(jpyWarning), null, undated, date).Complete,
            "Legacy precision descriptors without an applicability interval are incomplete");
        var reversedInterval = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(descriptor).Replace("2026-11-15", "2027-05-15"));
        var rejectedInterval = false;
        try { FrenchInvoice15CurrencyPrecisionTable.Load(reversedInterval, Convert.ToHexString(SHA256.HashData(reversedInterval))); }
        catch (InvalidDataException) { rejectedInterval = true; }
        check(rejectedInterval, "Empty precision applicability intervals are rejected");
        var duplicateDescriptor = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(descriptor).Replace("\"JPY\":0", "\"JPY\":0,\"JPY\":2"));
        var rejectedDuplicate = false;
        try { FrenchInvoice15CurrencyPrecisionTable.Load(duplicateDescriptor, Convert.ToHexString(SHA256.HashData(duplicateDescriptor))); }
        catch (InvalidDataException) { rejectedDuplicate = true; }
        var rejectedHash = false;
        try { FrenchInvoice15CurrencyPrecisionTable.Load(descriptor, new string('0', 64)); }
        catch (InvalidDataException) { rejectedHash = true; }
        check(rejectedDuplicate && rejectedHash, "Duplicate precision entries and untrusted descriptor hashes are rejected");
        var withTyped = Document("cii", Fx, "10.00").Replace("<ram:NetPriceProductTradePrice>", "<ram:NetPriceProductTradePrice><ram:TypeCode>AAK</ram:TypeCode><ram:ChargeAmount>20</ram:ChargeAmount></ram:NetPriceProductTradePrice><ram:NetPriceProductTradePrice>");
        check(Check(withTyped).Complete && Check(withTyped).Issues.Count == 0, "Typed net prices do not replace the applied price");
        var groupWithoutAmounts = Document("cii", Fx, "10.00").Replace("<ram:SpecifiedLineTradeAgreement>", "<ram:AssociatedDocumentLineDocument><ram:LineStatusReasonCode>GROUP</ram:LineStatusReasonCode></ram:AssociatedDocumentLineDocument><ram:SpecifiedLineTradeAgreement>");
        var groupStart = groupWithoutAmounts.IndexOf("<ram:SpecifiedLineTradeSettlement>", StringComparison.Ordinal);
        var groupEnd = groupWithoutAmounts.IndexOf("</ram:SpecifiedLineTradeSettlement>", StringComparison.Ordinal) + "</ram:SpecifiedLineTradeSettlement>".Length;
        groupWithoutAmounts = groupWithoutAmounts.Remove(groupStart, groupEnd - groupStart);
        check(Check(groupWithoutAmounts).Complete && Check(groupWithoutAmounts).Issues.Count == 0, "GROUP lines do not require calculation inputs");
    }

    private static FrenchInvoice15BusinessResult Check(string xml) => FrenchInvoice15LineCalculationSupplement.Check(Encoding.UTF8.GetBytes(xml));

    private static string Document(string syntax, string profile, string amount, string quantity = "2", string basis = "1", string? charge = null, string? allowance = null)
    {
        if (syntax == "cii")
        {
            string Adjustment(bool isCharge, string? value) => value is null ? "" : "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>" + (isCharge ? "true" : "false") + "</udt:Indicator></ram:ChargeIndicator><ram:ActualAmount>" + value + "</ram:ActualAmount></ram:SpecifiedTradeAllowanceCharge>";
            return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\"><rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>" + profile + "</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext><rsm:SupplyChainTradeTransaction><ram:IncludedSupplyChainTradeLineItem><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>5</ram:ChargeAmount><ram:BasisQuantity unitCode=\"C62\">" + basis + "</ram:BasisQuantity></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode=\"C62\">" + quantity + "</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement>" + Adjustment(true, charge) + Adjustment(false, allowance) + "<ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>" + amount + "</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode></ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
        }
        string UblAdjustment(bool isCharge, string? value) => value is null ? "" : "<cac:AllowanceCharge><cbc:ChargeIndicator>" + (isCharge ? "true" : "false") + "</cbc:ChargeIndicator><cbc:Amount currencyID=\"EUR\">" + value + "</cbc:Amount></cac:AllowanceCharge>";
        var name = syntax == "credit" ? "CreditNote" : "Invoice";
        return "<" + name + " xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:" + name + "-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:CustomizationID>" + profile + "</cbc:CustomizationID><cbc:ID>INV-1</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:" + name + "Line><cbc:" + (syntax == "credit" ? "CreditedQuantity" : "InvoicedQuantity") + " unitCode=\"C62\">" + quantity + "</cbc:" + (syntax == "credit" ? "CreditedQuantity" : "InvoicedQuantity") + "><cbc:LineExtensionAmount currencyID=\"EUR\">" + amount + "</cbc:LineExtensionAmount>" + UblAdjustment(true, charge) + UblAdjustment(false, allowance) + "<cac:Price><cbc:PriceAmount currencyID=\"EUR\">5</cbc:PriceAmount><cbc:BaseQuantity unitCode=\"C62\">" + basis + "</cbc:BaseQuantity></cac:Price></cac:" + name + "Line></" + name + ">";
    }
}
