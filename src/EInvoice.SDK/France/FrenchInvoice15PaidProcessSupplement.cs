// Checks monetary totals and payment-date evidence for already-paid French invoices.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Independently authenticated payment date bound to exact invoice bytes.</summary>
public sealed record FrenchPaidPayment15Evidence(string InputSha256, DateOnly? PaymentDate);

/// <summary>Applies BR-FR-CO-09 to already-paid billing processes.</summary>
public static class FrenchInvoice15PaidProcessSupplement
{
    /// <summary>Checks an already-paid invoice with source-bound, caller-authenticated payment evidence.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchPaidPayment15Evidence evidence, DateOnly? legacyPaymentDate = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        var snapshot = (byte[])xml.Clone();
        var bound = string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) &&
            evidence.PaymentDate is not null && (legacyPaymentDate is null || legacyPaymentDate == evidence.PaymentDate);
        var result = Check(snapshot, bound ? evidence.PaymentDate : null);
        if (bound) return result;
        return new(false, result.Issues.Concat([new Issue("france-invoice-1.5", "information", "Payment-date evidence is missing, mismatched or conflicts with legacy context.")]).ToArray());
    }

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
            var ambiguousDueContainer = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                isCii = true;
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                var processGroups = contexts.Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Take(2).ToArray();
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlement = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (contexts.Length != 1 || processGroups.Length != 1 || transactions.Length != 1 || settlement.Length != 1) return Incomplete();
                processes = processGroups.Elements(ram + "ID");
                totals = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
                currencies = settlement.Elements(ram + "InvoiceCurrencyCode");
                var dateContainers = settlement.Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Take(2).ToArray();
                ambiguousDueContainer = dateContainers.Length > 1 || dateContainers.Any(container => container.Elements().Where(e => e.Name == udt + "DateTimeString" || e.Name == udt + "DateTime").Take(2).Count() != 1);
                dates = dateContainers.Elements().Where(e => e.Name == udt + "DateTimeString" || e.Name == udt + "DateTime");
                gross = ram + "GrandTotalAmount"; prepaid = ram + "TotalPrepaidAmount"; payable = ram + "DuePayableAmount";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                isCii = false;
                processes = root.Elements(cbc + "ProfileID"); totals = root.Elements(cac + "LegalMonetaryTotal");
                currencies = root.Elements(cbc + "DocumentCurrencyCode");
                dates = FrenchUblDueDates.Read(root);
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
            var currencyBound = invoiceCurrency.Length <= 1 && invoiceCurrency.All(code => !code.HasElements && !string.IsNullOrWhiteSpace(code.Value)) &&
                (explicitCurrencies.Length == 0 || invoiceCurrency.Length == 1 && explicitCurrencies.All(c => c == invoiceCurrency[0].Value));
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
            var complete = currencyBound && (grossAmount is not null || missingGross) && (paidAmount is not null || missingPaid) && (payableAmount is not null || missingPayable);
            if (currencyBound && grossAmount is not null && paidAmount is not null && grossAmount != paidAmount)
                findings.Add(Error("The prepaid amount must equal the tax-inclusive total for an already-paid invoice."));
            if (payableAmount is not null && payableAmount != 0)
                findings.Add(Error("The payable amount must be zero for an already-paid invoice."));
            var due = dates.Take(2).ToArray();
            if (ambiguousDueContainer) complete = false;
            else if (due.Length == 0)
            {
                if (isCii && root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Any()) complete = false;
                else findings.Add(Error("The payment date must be supplied as the due date for an already-paid invoice."));
            }
            else if (due.Length != 1 || !(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(due[0], out var date)
                : FrenchInvoice15DateSupplement.TryReadUblDate(due[0], out date))) complete = false;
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
