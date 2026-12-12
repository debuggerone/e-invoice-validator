using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchInvoicePartialInputCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
        static bool Error(FrenchInvoice15BusinessResult r, string rule) => r.Issues.Any(i => i.Rule == rule && i.Severity == "error");
        const string ubl = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:IssueDate>1999-12-31</cbc:IssueDate><cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:TaxCurrencyCode>EUR</cbc:TaxCurrencyCode><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">3.00</cbc:TaxAmount></cac:TaxTotal></Invoice>""";
        var ambiguousIdentity = FrenchInvoice15IdentitySupplement.Check(Bytes(ubl.Replace("<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode>",
            "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>")));
        check(!ambiguousIdentity.Complete && Error(ambiguousIdentity, "BR-FR-03"),
            "Ambiguous unrelated identity fields do not hide an independently invalid issue year");
        var duplicateDates = FrenchInvoice15IdentitySupplement.Check(Bytes(ubl.Replace("<cbc:IssueDate>1999-12-31</cbc:IssueDate>",
            "<cbc:IssueDate>1999-12-31</cbc:IssueDate><cbc:IssueDate>2026-01-01</cbc:IssueDate>")));
        check(!duplicateDates.Complete && !Error(duplicateDates, "BR-FR-03"),
            "Conflicting issue dates do not select an issue year");
        var credit = ubl.Replace("<Invoice ", "<CreditNote ").Replace("</Invoice>", "</CreditNote>")
            .Replace("schema:xsd:Invoice-2", "schema:xsd:CreditNote-2")
            .Replace("<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode>",
                "<cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>");
        check(Error(FrenchInvoice15IdentitySupplement.Check(Bytes(credit)), "BR-FR-03"),
            "The independent issue-year finding also applies to UBL credit notes");

        var invoice = Bytes(ubl);
        var facts = new FrenchAccountingVat15Evidence(Convert.ToHexString(SHA256.HashData(invoice)), 0, false);
        var absent = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(invoice, facts);
        var present = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(invoice, facts with { IsAccountingVatTotal = true });
        var composite = new French15CompositeValidator(package).CheckInvoice(invoice, false, null,
            context: new FrenchInvoiceContext15Evidence(null, null, null) { AccountingVat = facts });
        check(absent.Complete && Error(absent, "BR-FR-CO-12") && present.Complete && !Error(present, "BR-FR-CO-12"),
            "Authenticated classification resolves an unclassified accounting VAT total in either direction");
        check(composite.Issues.Any(i => i.Rule == "BR-FR-CO-12" && i.Severity == "error") &&
            composite.Issues.Any(i => i.Rule == "BR-FR-03" && i.Severity == "error"),
            "Invoice composite preserves independent accounting and date findings");
        var twoUnknown = Bytes(ubl.Replace("</Invoice>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">4.00</cbc:TaxAmount></cac:TaxTotal></Invoice>"));
        var twoFacts = new FrenchAccountingVat15Evidence(Convert.ToHexString(SHA256.HashData(twoUnknown)), 0, true);
        check(!FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(twoUnknown, twoFacts).Complete,
            "One authenticated total does not classify a second unidentified EUR total");
        var otherVat = Bytes(ubl.Replace("</Invoice>", "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">4.00</cbc:TaxAmount><cac:TaxSubtotal><cac:TaxCategory><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal></Invoice>"));
        var otherFacts = new FrenchAccountingVat15Evidence(Convert.ToHexString(SHA256.HashData(otherVat)), 0, false);
        check(FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(otherVat, otherFacts) is { Complete: true, Issues.Count: 0 },
            "Negative classification permits an independently identified EUR VAT total in another group");
        var noEuro = Bytes(ubl.Replace("currencyID=\"EUR\"", "currencyID=\"USD\""));
        var stale = FrenchInvoice15AccountingCurrencySupplement.CheckWithEvidence(noEuro, facts);
        check(!stale.Complete && Error(stale, "BR-FR-CO-12"),
            "Stale accounting evidence cannot hide an independently absent EUR total");
        const string cii = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode><a:TaxCurrencyCode>EUR</a:TaxCurrencyCode><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="USD">1</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation><a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID="USD">2</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var duplicatedTotals = FrenchInvoice15AccountingCurrencySupplement.Check(Bytes(cii));
        check(!duplicatedTotals.Complete && Error(duplicatedTotals, "BR-FR-CO-12"),
            "Duplicate CII monetary summations do not hide a definitely missing EUR VAT total");
        var thirdEuro = Bytes(cii.Replace("</a:ApplicableHeaderTradeSettlement>",
            "<a:SpecifiedTradeSettlementHeaderMonetarySummation><a:TaxTotalAmount currencyID=\"EUR\">3</a:TaxTotalAmount></a:SpecifiedTradeSettlementHeaderMonetarySummation></a:ApplicableHeaderTradeSettlement>"));
        var thirdEuroResult = FrenchInvoice15AccountingCurrencySupplement.Check(thirdEuro);
        check(!thirdEuroResult.Complete && !Error(thirdEuroResult, "BR-FR-CO-12"),
            "A later CII monetary summation prevents a false missing-EUR finding");
        var ciiIdentity = Bytes(cii.Replace("<r:SupplyChainTradeTransaction>",
            "<r:ExchangedDocument><a:IssueDateTime><u:DateTimeString xmlns:u=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\" format=\"102\">19991231</u:DateTimeString></a:IssueDateTime></r:ExchangedDocument><r:SupplyChainTradeTransaction>")
            .Replace("<a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode>", "<a:InvoiceCurrencyCode>USD</a:InvoiceCurrencyCode><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode>"));
        check(Error(FrenchInvoice15IdentitySupplement.Check(ciiIdentity), "BR-FR-03"),
            "An independently invalid CII issue year survives unrelated duplicate identity fields");
        var ciiCard = Bytes(cii.Replace("</a:ApplicableHeaderTradeSettlement>",
            "<a:SpecifiedTradeSettlementFinancialCard><a:ValidFromDateTime>31121999</a:ValidFromDateTime></a:SpecifiedTradeSettlementFinancialCard></a:ApplicableHeaderTradeSettlement>"));
        var cardFacts = new FrenchInvoiceContext15Evidence(null, null, null)
        {
            CardDateInputSha256 = Convert.ToHexString(SHA256.HashData(ciiCard)),
            CardDateFormats = new Dictionary<int, string> { [0] = "4" }
        };
        var cardComposite = new French15CompositeValidator(package).CheckInvoice(ciiCard, false, null, context: cardFacts);
        var staleCardComposite = new French15CompositeValidator(package).CheckInvoice(ciiCard, false, null,
            context: cardFacts with { CardDateInputSha256 = new string('0', 64) });
        check(cardComposite.Issues.Any(i => i.Rule == "BR-FR-03" && i.Severity == "error") &&
            !staleCardComposite.Issues.Any(i => i.Rule == "BR-FR-03" && i.Severity == "error"),
            "The invoice composite uses only source-bound card-date evidence");
        check(FrenchInvoiceIntakePolicy.Assess(long.MaxValue, long.MaxValue, 100_000_000) == FrenchInvoiceIntakeOutcome.AboveFrenchThreshold &&
            FrenchInvoiceIntakePolicy.Assess(99_999_999, 1, 100_000_000) == FrenchInvoiceIntakeOutcome.WithinCapacity,
            "Intake size assessment handles large disjoint sizes without overflow and preserves the boundary");

        const string grouped = """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:TypeCode>261</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID><a:LineStatusReasonCode>GROUP</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument></a:IncludedSupplyChainTradeLineItem><a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>1</a:LineID><a:LineStatusReasonCode>DETAIL</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument></a:IncludedSupplyChainTradeLineItem></r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>""";
        var bd14 = FrenchMultiSeller15Supplement.Check(Bytes(grouped));
        var ambiguousType = FrenchMultiSeller15Supplement.Check(Bytes(grouped.Replace("<a:TypeCode>261</a:TypeCode>", "<a:TypeCode>261</a:TypeCode><a:TypeCode>380</a:TypeCode>")));
        check(!bd14.Complete && bd14.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "information") &&
            !bd14.Issues.Any(i => i.Rule == "BR-FR-BD-14" && i.Severity == "error") &&
            !ambiguousType.Issues.Any(i => i.Rule == "BR-FR-BD-14"),
            "BD-14 source conflict survives unrelated duplicate line IDs without selecting an ambiguous type");
        var uniqueLines = grouped.Replace("<a:LineID>1</a:LineID><a:LineStatusReasonCode>DETAIL", "<a:LineID>2</a:LineID><a:LineStatusReasonCode>DETAIL")
            .Replace("<a:TypeCode>261</a:TypeCode>", "<a:TypeCode>261</a:TypeCode><a:TypeCode>380</a:TypeCode>");
        var typeAndSeller = FrenchMultiSeller15Supplement.Check(Bytes(uniqueLines));
        check(!typeAndSeller.Complete && typeAndSeller.Issues.Any(i => i.Rule == "BR-FR-MV-06" && i.Severity == "error") &&
            !typeAndSeller.Issues.Any(i => i.Rule == "BR-FR-BD-14"),
            "An ambiguous grouped invoice type does not hide an independent seller finding");
    }
}
