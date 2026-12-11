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
            var ambiguousPayableGroup = false;
            XName code, accountName, cardName, cardNumber;
            XName[] accountIds;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                var settlements = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length != 1) return Incomplete();
                var settlement = settlements[0];
                payments = settlement.Elements(ram + "SpecifiedTradeSettlementPaymentMeans").Take(10001).ToArray();
                var monetaryGroups = settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                ambiguousPayableGroup = monetaryGroups.Length != 1;
                payable = monetaryGroups.Elements(ram + "DuePayableAmount").Take(2).ToArray();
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
                var monetaryGroups = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                ambiguousPayableGroup = monetaryGroups.Length != 1;
                payable = monetaryGroups.Elements(cbc + "PayableAmount").Take(2).ToArray();
                // AFNOR 1.5 maps BT-9 to different UBL locations for invoices
                // and credit notes; an unrelated due date cannot satisfy it.
                dates = root.Name.LocalName == "Invoice"
                    ? root.Elements(cbc + "DueDate").Take(2).ToArray()
                    : payments.Elements(cbc + "PaymentDueDate").Take(2).ToArray();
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
                // The published UBL BR-61 assertion applies XPath normalize-space
                // to BT-81. CII's historical rule matches the raw text instead;
                // padded transfer codes there remain inconclusive until the two
                // source representations are reconciled.
                var rawCode = values.Length == 1 && !values[0].HasElements ? values[0].Value : null;
                var normalizedCode = rawCode?.Trim(' ', '\t', '\r', '\n');
                var ciiCodeAmbiguous = root.Name == cii + "CrossIndustryInvoice" && rawCode != normalizedCode && normalizedCode is ("30" or "58");
                if (ciiCodeAmbiguous) complete = false;
                var transfer = root.Name == cii + "CrossIndustryInvoice" ? rawCode : normalizedCode;
                if (!ciiCodeAmbiguous && transfer is ("30" or "58"))
                {
                    var accounts = payment.Elements(accountName).Take(10001).ToArray();
                    if (accounts.Length > 10000) { complete = false; break; }
                    var anyAccountId = false;
                    var ambiguousAccount = false;
                    var accountsTruncated = false;
                    foreach (var account in accounts)
                    {
                        var identifiers = account.Elements().Where(e => accountIds.Contains(e.Name)).Take(3).ToArray();
                        if (identifiers.Any(id => id.HasElements) || identifiers.GroupBy(id => id.Name).Any(group => group.Count() > 1))
                        { ambiguousAccount = true; continue; }
                        if (identifiers.Any(id => !string.IsNullOrWhiteSpace(id.Value))) anyAccountId = true;
                        else issues.Add(new Issue("france-invoice-1.5", "error", "A credit-transfer account requires an identifier.", "BR-50"));
                        if (issues.Count >= 1000) { complete = false; accountsTruncated = true; break; }
                    }
                    if (ambiguousAccount) complete = false;
                    else if (!accountsTruncated && !anyAccountId) issues.Add(new Issue("france-invoice-1.5", "error", "A credit transfer requires a payment account identifier.", "BR-61"));
                }
                if (issues.Count >= 1000) { complete = false; break; }
                var cards = payment.Elements(cardName).Take(10001).ToArray();
                if (cards.Length > 10000) complete = false;
                foreach (var card in cards.Take(10000))
                {
                    var numbers = card.Elements(cardNumber).Take(2).ToArray();
                    // AFNOR also maps UBL NetworkID as a leading card digit;
                    // its treatment conflicts with the suffix-only wording.
                    if (root.Name != cii + "CrossIndustryInvoice" && card.Elements(cbc + "NetworkID").Any()) complete = false;
                    if (numbers.Length == 0 || numbers.Length == 1 && !numbers[0].HasElements && string.IsNullOrWhiteSpace(numbers[0].Value))
                        issues.Add(new Issue("france-invoice-1.5", "error", "Payment card information requires the card account number's last digits.", "BR-51"));
                    else if (numbers.Length != 1 || numbers[0].HasElements) complete = false;
                    else
                    {
                        var value = numbers[0].Value;
                        var visibleDigits = value.Count(c => c is >= '0' and <= '9');
                        var nonAsciiDigits = value.Any(c => char.IsDigit(c) && c is not (>= '0' and <= '9'));
                        if (nonAsciiDigits) complete = false;
                        else if (visibleDigits < 4)
                            issues.Add(new Issue("france-invoice-1.5", "error", "Payment card information must show at least four card-number digits.", "BR-51"));
                        else
                        {
                            var trailingDigits = 0;
                            for (var index = value.Length - 1; index >= 0; index--)
                            {
                                var character = value[index];
                                if (character is >= '0' and <= '9') trailingDigits++;
                                else if (!char.IsWhiteSpace(character) && character != '-') break;
                            }
                            // The 1.5 text and historical syntax rules differ on
                            // whether leading digits may also be disclosed.
                            if (trailingDigits < 4 || visibleDigits > 6) complete = false;
                        }
                        if (visibleDigits > 10)
                            issues.Add(new Issue("france-invoice-1.5", "warning", "The card account number exposes more than ten digits.", "BR-51"));
                    }
                    if (issues.Count >= 1000) break;
                }
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (ambiguousPayableGroup || payable.Length != 1 || payable[0].HasElements || !FrenchCdar15Supplement.ValidAmount(payable[0].Value) ||
                !decimal.TryParse(payable[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var due)) complete = false;
            else if (due > 0)
            {
                // A valid alternative does not resolve duplicate or malformed due-date
                // fields. Preserve any independent BR-49/50/61 findings above.
                if (dates.Length > 1 || dateContainers.Length > 1 ||
                    dateContainers.Any(container => container.Elements(udt + "DateTimeString").Count() != 1) ||
                    dates.Any(date => date.HasElements || string.IsNullOrWhiteSpace(date.Value)) ||
                    terms.Any(term => term.HasElements || string.IsNullOrWhiteSpace(term.Value)))
                    complete = false;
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
