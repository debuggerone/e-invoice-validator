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
            XName code, accountName, cardName, cardNumber;
            XName[] accountIds;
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
                accountName = ram + "PayeePartyCreditorFinancialAccount";
                accountIds = [ram + "IBANID", ram + "ProprietaryID"];
                cardName = ram + "ApplicableTradeSettlementFinancialCard"; cardNumber = ram + "ID";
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
                accountName = cac + "PayeeFinancialAccount";
                accountIds = [cbc + "ID"];
                cardName = cac + "CardAccount"; cardNumber = cbc + "PrimaryAccountNumberID";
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
                if (values.Length == 1 && !values[0].HasElements && (values[0].Value is "30" or "58"))
                {
                    var accounts = payment.Elements(accountName).Take(10001).ToArray();
                    if (accounts.Length > 10000) { complete = false; break; }
                    var anyAccountId = false;
                    var ambiguousAccount = false;
                    foreach (var account in accounts)
                    {
                        var identifiers = account.Elements().Where(e => accountIds.Contains(e.Name)).Take(3).ToArray();
                        if (identifiers.Any(id => id.HasElements) || identifiers.GroupBy(id => id.Name).Any(group => group.Count() > 1))
                        { ambiguousAccount = true; continue; }
                        if (identifiers.Any(id => !string.IsNullOrWhiteSpace(id.Value))) anyAccountId = true;
                        else issues.Add(new Issue("france-invoice-1.5", "error", "A credit-transfer account requires an identifier.", "BR-50"));
                        if (issues.Count >= 1000) { complete = false; break; }
                    }
                    if (ambiguousAccount) complete = false;
                    else if (!anyAccountId) issues.Add(new Issue("france-invoice-1.5", "error", "A credit transfer requires a payment account identifier.", "BR-61"));
                }
                var cardNumbers = payment.Elements(cardName).Elements(cardNumber).Take(10001).ToArray();
                if (cardNumbers.Length > 10000) complete = false;
                foreach (var number in cardNumbers.Take(10000))
                {
                    if (number.HasElements) { complete = false; continue; }
                    if (number.Value.Count(c => c is >= '0' and <= '9') > 10)
                        issues.Add(new Issue("france-invoice-1.5", "warning", "The card account number exposes more than ten digits.", "BR-51"));
                    if (issues.Count >= 1000) break;
                }
                if (issues.Count >= 1000) { complete = false; break; }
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
