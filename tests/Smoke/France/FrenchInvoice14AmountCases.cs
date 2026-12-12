using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchInvoice14AmountCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string invoice = """
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
              <cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>
              <cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
              <cac:TaxTotal><cbc:TaxAmount currencyID="EUR">20.00</cbc:TaxAmount><cac:TaxSubtotal>
                <cbc:TaxableAmount currencyID="EUR">100.00</cbc:TaxableAmount><cbc:TaxAmount currencyID="EUR">20.00</cbc:TaxAmount>
                <cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory>
              </cac:TaxSubtotal></cac:TaxTotal>
              <cac:LegalMonetaryTotal><cbc:LineExtensionAmount currencyID="EUR">100.00</cbc:LineExtensionAmount><cbc:TaxExclusiveAmount currencyID="EUR">100.00</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount currencyID="EUR">120.00</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal>
            </Invoice>
            """;
        static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        var good = Bytes(invoice);
        check(FrenchInvoice14VatAmount.Check(good) is { Complete: true, Issues.Count: 0 } &&
              FrenchInvoice14NetTotal.Check(good) is { Complete: true, Issues.Count: 0 } &&
              FrenchInvoice14GrossTotal.Check(good) is { Complete: true, Issues.Count: 0 },
              "French invoice amount checks accept reconciled VAT, net and gross totals");

        var wrongVat = invoice.Replace("<cbc:TaxableAmount currencyID=\"EUR\">100.00</cbc:TaxableAmount><cbc:TaxAmount currencyID=\"EUR\">20.00", "<cbc:TaxableAmount currencyID=\"EUR\">100.00</cbc:TaxableAmount><cbc:TaxAmount currencyID=\"EUR\">25.00");
        check(FrenchInvoice14VatAmount.Check(Bytes(wrongVat)).Issues.Any(i => i.Rule == "BR-CO-17"),
              "French invoice VAT breakdown reports a calculated amount mismatch");
        var wrongNet = invoice.Replace("<cbc:TaxExclusiveAmount currencyID=\"EUR\">100.00", "<cbc:TaxExclusiveAmount currencyID=\"EUR\">90.00");
        check(FrenchInvoice14NetTotal.Check(Bytes(wrongNet)).Issues.Any(i => i.Rule == "BR-CO-13"),
              "French invoice net total reconciles line amounts, allowances and charges");
        var wrongGross = invoice.Replace("<cbc:TaxInclusiveAmount currencyID=\"EUR\">120.00", "<cbc:TaxInclusiveAmount currencyID=\"EUR\">125.00");
        check(FrenchInvoice14GrossTotal.Check(Bytes(wrongGross)).Issues.Any(i => i.Rule == "BR-CO-15"),
              "French invoice gross total reconciles net and VAT amounts");
    }
}
