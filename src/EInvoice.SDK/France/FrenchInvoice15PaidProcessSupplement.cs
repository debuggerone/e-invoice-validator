// Checks monetary totals and payment-date evidence for already-paid French invoices.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Applies BR-FR-CO-09 to already-paid billing processes.</summary>
public static class FrenchInvoice15PaidProcessSupplement
{
    /// <param name="paymentDate">Independently established actual payment date, if available.</param>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, DateOnly? paymentDate = null)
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
            IEnumerable<XElement> processes, totals, dates, currencies;
            XName gross, prepaid, payable;
            bool isCii;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                isCii = true;
                processes = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID");
                var settlement = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement");
                totals = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
                currencies = settlement.Elements(ram + "InvoiceCurrencyCode");
                dates = settlement.Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Elements(udt + "DateTimeString");
                gross = ram + "GrandTotalAmount"; prepaid = ram + "TotalPrepaidAmount"; payable = ram + "DuePayableAmount";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                isCii = false;
                processes = root.Elements(cbc + "ProfileID"); totals = root.Elements(cac + "LegalMonetaryTotal");
                currencies = root.Elements(cbc + "DocumentCurrencyCode");
                dates = root.Elements(cbc + "DueDate").Concat(root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate"));
                gross = cbc + "TaxInclusiveAmount"; prepaid = cbc + "PrepaidAmount"; payable = cbc + "PayableAmount";
            }
            else return Incomplete();
            var process = processes.Take(2).ToArray();
            if (process.Length != 1 || process[0].HasElements || string.IsNullOrWhiteSpace(process[0].Value)) return Incomplete();
            if (process[0].Value is not ("B2" or "S2" or "M2")) return new(true, []);
            var monetary = totals.Take(2).ToArray();
            if (monetary.Length != 1) return Incomplete();
            var explicitCurrencies = monetary[0].Elements().Where(e => e.Name == gross || e.Name == prepaid || e.Name == payable)
                .Select(e => (string?)e.Attribute("currencyID")).Where(c => c is not null).ToArray();
            var invoiceCurrency = currencies.Take(2).ToArray();
            if (explicitCurrencies.Length != 0 && (invoiceCurrency.Length != 1 || invoiceCurrency[0].HasElements ||
                string.IsNullOrWhiteSpace(invoiceCurrency[0].Value) || explicitCurrencies.Any(c => c != invoiceCurrency[0].Value))) return Incomplete();
            decimal? Amount(XName name)
            {
                var fields = monetary[0].Elements(name).Take(2).ToArray();
                if (fields.Length != 1 || fields[0].HasElements || !FrenchCdar15Supplement.ValidAmount(fields[0].Value) ||
                    !decimal.TryParse(fields[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) return null;
                return value;
            }
            var grossAmount = Amount(gross); var paidAmount = Amount(prepaid); var payableAmount = Amount(payable);
            var findings = new List<Issue>();
            var missingGross = !monetary[0].Elements(gross).Any();
            var missingPaid = !monetary[0].Elements(prepaid).Any();
            var missingPayable = !monetary[0].Elements(payable).Any();
            if (missingGross || missingPaid || missingPayable)
                findings.Add(Error("An already-paid invoice requires gross, prepaid and payable amounts."));
            var complete = (grossAmount is not null || missingGross) && (paidAmount is not null || missingPaid) && (payableAmount is not null || missingPayable);
            if (grossAmount is not null && paidAmount is not null && grossAmount != paidAmount)
                findings.Add(Error("The prepaid amount must equal the tax-inclusive total for an already-paid invoice."));
            if (payableAmount is not null && payableAmount != 0)
                findings.Add(Error("The payable amount must be zero for an already-paid invoice."));
            var due = dates.Take(2).ToArray();
            if (due.Length == 0)
            {
                if (isCii && root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Any()) complete = false;
                else findings.Add(Error("The payment date must be supplied as the due date for an already-paid invoice."));
            }
            else if (due.Length != 1 || due[0].HasElements || (isCii && (string?)due[0].Attribute("format") != "102") ||
                !DateOnly.TryParseExact(due[0].Value, isCii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) complete = false;
            else if (paymentDate is null) complete = false;
            else if (date != paymentDate) findings.Add(Error("The due date does not match the independently established payment date."));
            if (!complete) findings.Add(new Issue("france-invoice-1.5", "information", "Payment totals or independently established payment date are incomplete."));
            return new(complete, findings.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static Issue Error(string message) => new("france-invoice-1.5", "error", message, "BR-FR-CO-09");
    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Already-paid invoice context could not be established unambiguously.")]);
}
