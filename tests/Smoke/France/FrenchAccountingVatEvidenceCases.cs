using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchAccountingVatEvidenceCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        const string invoice = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">2.00</cbc:TaxAmount></cac:TaxTotal><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">3.00</cbc:TaxAmount></cac:TaxTotal></Invoice>""";
        static byte[] Bytes(string xml) => Encoding.UTF8.GetBytes(xml);
        static FrenchAccountingVat15Evidence Facts(byte[] xml, bool first, bool second) =>
            new(Convert.ToHexString(SHA256.HashData(xml)), 0, first) { AdditionalTaxTotals = new Dictionary<int, bool> { [1] = second } };
        static bool Error(FrenchInvoice15BusinessResult result, string rule) => result.Issues.Any(i => i.Rule == rule && i.Severity == "error");
        var xml = Bytes(invoice);
        var facts = Facts(xml, false, true);
        var good = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, facts);
        var presence = FrenchInvoice15AccountingVatPresence.CheckWithEvidence(xml, facts);
        var unknown = FrenchInvoice15AccountingVatPresence.Check(xml);
        var absent = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, Facts(xml, false, false));
        var absentPresence = FrenchInvoice15AccountingVatPresence.CheckWithEvidence(xml, Facts(xml, false, false));
        var duplicate = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, Facts(xml, true, true));
        var incompleteFacts = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, facts with { AdditionalTaxTotals = null });
        var composite = new French15CompositeValidator(package).CheckInvoice(xml, false, null,
            context: new FrenchInvoiceContext15Evidence(null, null, null) { AccountingVat = Facts(xml, false, false) });
        check(good.Complete && !Error(good, "BR-FR-CO-12") && presence.Complete && !Error(presence, "BR-53") && !unknown.Complete &&
            absent.Complete && Error(absent, "BR-FR-CO-12") && absentPresence.Complete && Error(absentPresence, "BR-53") &&
            !duplicate.Complete && !incompleteFacts.Complete &&
            composite.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
            composite.Issues.Any(i => i.Rule == "BR-53" && i.Severity == "error"),
            "Multiple source-bound accounting classifications decide both rules without assuming unidentified taxes are VAT");

        var conflict = facts with { AdditionalTaxTotals = new Dictionary<int, bool> { [0] = true, [1] = true } };
        var conflictResult = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, conflict);
        var stale = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, facts with { InputSha256 = new string('0', 64) });
        var outOfRange = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(xml, facts with { AdditionalTaxTotals = new Dictionary<int, bool> { [9] = true } });
        check(!conflictResult.Complete && !stale.Complete && !outOfRange.Complete &&
            !Error(conflictResult, "BR-FR-CO-12") && !Error(stale, "BR-FR-CO-12"),
            "Conflicting, stale and out-of-range total classifications remain incomplete");

        const string unknownSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">3.00</cbc:TaxAmount><cac:TaxCategory/></cac:TaxSubtotal>";
        const string vatSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">3.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        const string otherSubtotal = "<cac:TaxSubtotal><cbc:TaxAmount currencyID=\"EUR\">1.00</cbc:TaxAmount><cac:TaxCategory><cac:TaxScheme><cbc:ID>OTH</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal>";
        var single = invoice.Replace("<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">2.00</cbc:TaxAmount></cac:TaxTotal>", "")
            .Replace("</cac:TaxTotal>", unknownSubtotal + "</cac:TaxTotal>");
        var subtotalXml = Bytes(single);
        var subtotalFacts = new FrenchAccountingVat15Evidence(Convert.ToHexString(SHA256.HashData(subtotalXml)), 0, true);
        var subtotalVat = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(subtotalXml, subtotalFacts);
        var subtotalNonVat = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(subtotalXml, subtotalFacts with { IsAccountingVatTotal = false });
        var subtotalPresence = FrenchInvoice15AccountingVatPresence.CheckWithEvidence(subtotalXml, subtotalFacts);
        var knownVatXml = Bytes(single.Replace(unknownSubtotal, vatSubtotal));
        var contradictVat = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(knownVatXml,
            new(Convert.ToHexString(SHA256.HashData(knownVatXml)), 0, false));
        var mixedXml = Bytes(single.Replace(unknownSubtotal, unknownSubtotal + otherSubtotal));
        var nonzeroOther = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(mixedXml,
            new(Convert.ToHexString(SHA256.HashData(mixedXml)), 0, true));
        var zeroXml = Bytes(Encoding.UTF8.GetString(mixedXml).Replace(">1.00</cbc:TaxAmount>", ">0.00</cbc:TaxAmount>"));
        var zeroOther = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(zeroXml,
            new(Convert.ToHexString(SHA256.HashData(zeroXml)), 0, true));
        check(subtotalVat.Complete && !Error(subtotalVat, "BR-FR-CO-12") && subtotalPresence.Complete &&
            subtotalNonVat.Complete && Error(subtotalNonVat, "BR-FR-CO-12") &&
            !contradictVat.Complete && !Error(contradictVat, "BR-FR-CO-12") && !nonzeroOther.Complete && zeroOther.Complete,
            "Subtotal evidence resolves unknown tax types without overriding explicit VAT or nonzero other taxes");

        FrenchInvoice15BusinessResult WithMissingCurrency(string subtotals)
        {
            var input = Bytes(single.Replace("</Invoice>", "<cac:TaxTotal><cbc:TaxAmount>1.00</cbc:TaxAmount>" + subtotals + "</cac:TaxTotal></Invoice>"));
            return FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(input,
                new(Convert.ToHexString(SHA256.HashData(input)), 0, false));
        }
        var otherOnly = WithMissingCurrency(otherSubtotal);
        var possibleVat = WithMissingCurrency(otherSubtotal + unknownSubtotal);
        var explicitVat = WithMissingCurrency(otherSubtotal + vatSubtotal);
        check(!otherOnly.Complete && Error(otherOnly, "BR-FR-CO-12") &&
            !possibleVat.Complete && !Error(possibleVat, "BR-FR-CO-12") &&
            !explicitVat.Complete && !Error(explicitVat, "BR-FR-CO-12"),
            "A missing currency hides the missing EUR VAT finding only when the group could contain VAT");

        var credit = invoice.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>")
            .Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2");
        var creditXml = Bytes(credit);
        check(FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(creditXml, Facts(creditXml, false, true)).Complete &&
            FrenchInvoice15AccountingVatPresence.CheckWithEvidence(creditXml, Facts(creditXml, false, true)).Complete,
            "The same indexed evidence applies to UBL credit notes");

        var duplicateForeign = Bytes(invoice.Replace("<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode>",
            "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:DocumentCurrencyCode>GBP</cbc:DocumentCurrencyCode>")
            .Replace("<cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode>", "<cbc:TaxCurrencyCode>USD</cbc:TaxCurrencyCode><cbc:TaxCurrencyCode>GBP</cbc:TaxCurrencyCode>"));
        var duplicateResult = FrenchInvoice15AccountingCurrencySupplement.Check(duplicateForeign);
        var mixedCurrency = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(Encoding.UTF8.GetString(duplicateForeign).Replace("<cbc:DocumentCurrencyCode>GBP", "<cbc:DocumentCurrencyCode>EUR")));
        check(!duplicateResult.Complete && Error(duplicateResult, "BR-FR-CO-12") && !mixedCurrency.Complete && !Error(mixedCurrency, "BR-FR-CO-12"),
            "An independently wrong accounting currency is retained only when all invoice currencies are non-euro");

        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode><a:InvoiceCurrencyCode>GBP</a:InvoiceCurrencyCode><a:TaxCurrencyCode>USD</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="EUR">4.00</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var ciiResult = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(cii));
        check(!ciiResult.Complete && Error(ciiResult, "BR-FR-CO-12"),
            "CII duplicate non-euro invoice currencies retain the independent accounting-currency error");
        var secondSettlement = "<a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>GBP</a:InvoiceCurrencyCode><a:TaxCurrencyCode>GBP</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID=\"GBP\">5</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement>";
        var ambiguousCii = cii.Replace("currencyID=\"EUR\"", "currencyID=\"USD\"")
            .Replace("</r:SupplyChainTradeTransaction>", secondSettlement + "</r:SupplyChainTradeTransaction>");
        var ambiguousCiiResult = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(ambiguousCii));
        var maybeEuro = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(ambiguousCii.Replace("currencyID=\"GBP\"", "currencyID=\"EUR\"")));
        var maybeCurrency = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(ambiguousCii.Replace("<a:InvoiceCurrencyCode>GBP</a:InvoiceCurrencyCode>", "<a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>")));
        check(!ambiguousCiiResult.Complete && ambiguousCiiResult.Issues.Count(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") == 2 &&
            !maybeEuro.Complete && maybeEuro.Issues.Count(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") == 1 &&
            !maybeCurrency.Complete && !Error(maybeCurrency, "BR-FR-CO-12"),
            "Ambiguous CII settlements retain only errors shared by all candidate settlements");
    }
}
