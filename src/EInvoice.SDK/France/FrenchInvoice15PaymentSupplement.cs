// Checks selected invoice payment instruction and payment-term requirements.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks payment means codes and the due-date or terms requirement.</summary>
public static class FrenchInvoice15PaymentSupplement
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
            XElement[] payments, payable, dates, terms, dateContainers;
            XName code;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var settlements = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return Incomplete();
                var settlement = settlements[0];
                payments = settlement.Elements(ram + "SpecifiedTradeSettlementPaymentMeans").Take(10001).ToArray();
                payable = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + "DuePayableAmount").Take(2).ToArray();
                var paymentTerms = settlement.Elements(ram + "SpecifiedTradePaymentTerms").Take(10001).ToArray();
                if (paymentTerms.Length > 10000) return Incomplete();
                dateContainers = paymentTerms.Elements(ram + "DueDateDateTime").Take(2).ToArray();
                dates = dateContainers.Elements(udt + "DateTimeString").Take(2).ToArray();
                terms = paymentTerms.Elements(ram + "Description").Take(10001).ToArray();
                code = ram + "TypeCode";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                payments = root.Elements(cac + "PaymentMeans").Take(10001).ToArray();
                payable = root.Elements(cac + "LegalMonetaryTotal").Elements(cbc + "PayableAmount").Take(2).ToArray();
                dates = root.Elements(cbc + "DueDate").Concat(payments.Elements(cbc + "PaymentDueDate")).Take(2).ToArray();
                dateContainers = [];
                terms = root.Elements(cac + "PaymentTerms").Elements(cbc + "Note").Take(10001).ToArray();
                code = cbc + "PaymentMeansCode";
            }
            else return Incomplete();
            if (payments.Length > 10000 || terms.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var payment in payments)
            {
                var values = payment.Elements(code).Take(2).ToArray();
                if (values.Length == 0 || values.Length == 1 && !values[0].HasElements && string.IsNullOrWhiteSpace(values[0].Value))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A payment instruction requires a payment means code.", "BR-49"));
                else if (values.Length != 1 || values[0].HasElements) complete = false;
                if (issues.Count == 1000) { complete = false; break; }
            }
            if (payable.Length != 1 || payable[0].HasElements || !FrenchCdar15Supplement.ValidAmount(payable[0].Value) ||
                !decimal.TryParse(payable[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var due)) complete = false;
            else if (due > 0)
            {
                var hasText = terms.Any(t => !t.HasElements && !string.IsNullOrWhiteSpace(t.Value));
                var hasDate = dates.Any(d => !d.HasElements && !string.IsNullOrWhiteSpace(d.Value));
                if (!hasText && !hasDate)
                {
                    if (dates.Length != 0 || terms.Length != 0 || dateContainers.Length != 0) complete = false;
                    else issues.Add(new Issue("france-invoice-1.5", "error", "A positive payable amount requires a due date or payment terms.", "BR-CO-25"));
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Payment instructions or payment terms could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Payment instructions or payment terms could not be assessed unambiguously.")]);
}
