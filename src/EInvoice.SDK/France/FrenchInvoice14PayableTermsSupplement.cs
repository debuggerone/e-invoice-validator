using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 payment due date or terms for a positive payable amount (BR-CO-25).</summary>
public static class FrenchInvoice14PayableTermsSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (isCii && profile == "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] totals, dates, terms;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                var sums = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                if (sums.Length > 1) return Incomplete();
                totals = sums.Elements(ram + "DuePayableAmount").Take(2).ToArray();
                var paymentTerms = settlements.Elements(ram + "SpecifiedTradePaymentTerms").Take(10001).ToArray();
                if (paymentTerms.Length > 10000) return Incomplete();
                terms = paymentTerms.Elements(ram + "Description").Take(10001).ToArray();
                var wrappers = paymentTerms.Elements(ram + "DueDateDateTime").Take(10001).ToArray();
                if (wrappers.Length > 10000 || wrappers.Any(w => w.Elements().Take(2).Count() != 1 || w.Elements().Any(v => v.Name != udt + "DateTimeString" && v.Name != udt + "DateTime"))) return Incomplete();
                dates = wrappers.Elements().Take(10001).ToArray();
            }
            else
            {
                var sums = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                if (sums.Length > 1) return Incomplete();
                totals = sums.Elements(cbc + "PayableAmount").Take(2).ToArray();
                terms = root.Elements(cac + "PaymentTerms").Elements(cbc + "Note").Take(10001).ToArray();
                dates = isInvoice ? root.Elements(cbc + "DueDate").Take(10001).ToArray() : root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate").Take(10001).ToArray();
            }
            if (totals.Length != 1 || totals[0].HasElements || !FrenchInvoice14GrossPrice.TrySign(totals[0].Value.Trim(' ', '\t', '\r', '\n'), out var payableSign) || terms.Length > 10000 || dates.Length > 10000) return Incomplete();
            // The rule depends only on the exact sign. Decimal parsing can
            // round a tiny positive source amount to zero and skip the rule.
            if (payableSign <= 0) return new(true, []);
            if (profile == "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended" &&
                double.TryParse(totals[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingWhite | System.Globalization.NumberStyles.AllowTrailingWhite,
                    System.Globalization.CultureInfo.InvariantCulture, out var sourceNumber) && sourceNumber == 0d) return Incomplete();
            var unknown = terms.Any(t => t.HasElements) || dates.Any(d => d.HasElements);
            if (terms.Any(t => !t.HasElements && !string.IsNullOrWhiteSpace(t.Value)) || dates.Any(d => !d.HasElements && !string.IsNullOrWhiteSpace(d.Value))) return new(true, []);
            // The official assertion tests node existence, so an empty
            // supplied node is inconclusive rather than a missing-node finding.
            if (unknown || terms.Length != 0 || dates.Length != 0) return Incomplete();
            return new(true, [new Issue("france-invoice-1.4", "error", "A positive payable amount requires a due date or payment terms.", "BR-CO-25")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Payment due date and terms could not be assessed unambiguously.")]);
}
