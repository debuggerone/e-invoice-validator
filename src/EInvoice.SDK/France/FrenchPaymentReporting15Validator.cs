using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected flow 10.2 and 10.4 payment checks; this is not schema or full reporting validation.</summary>
public static class FrenchPaymentReporting15Validator
{
    private static readonly HashSet<decimal> Rates = [0m, 10m, 13m, 20m, 8.5m, 19.6m, 2.1m, 5.5m, 7m, 20.6m, 1.05m, 0.9m, 1.75m, 9.2m, 9.6m];
    private static readonly Regex Number = new(@"^-?[0-9]+(?:\.[0-9]+)?$", RegexOptions.CultureInvariant);

    /// <summary>Checks present flow 10.2 and 10.4 currency codes against an explicitly trusted ISO 4217 list.</summary>
    public static FrenchReporting15Result CheckCurrencies(byte[] xml, French15CodeLists? codeLists)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var report = One(root, "PaymentsReport", true)!;
            var groups = report.Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            var count = 0;
            foreach (var group in groups)
            {
                XElement payment;
                try { payment = One(group, "Payment", true)!; }
                catch (InvalidDataException) { complete = false; continue; }
                foreach (var subtotal in payment.Elements("SubTotals"))
                {
                    if (++count > 10000) { complete = false; break; }
                    try
                    {
                        var currency = One(subtotal, "CurrencyCode", false);
                        if (currency is null) continue;
                        var code = Value(currency);
                        if (string.IsNullOrWhiteSpace(code))
                            issues.Add(new Issue("france-reporting-1.5", "error", "A present payment currency code must not be empty.", "FR-PPF-G1-10"));
                        else if (codeLists?.HasList("currency") != true) complete = false;
                        else if (!codeLists.Contains("currency", code))
                            issues.Add(new Issue("france-reporting-1.5", "error", "The payment currency is not in the trusted currency list.", "FR-PPF-G1-10"));
                    }
                    catch (InvalidDataException) { complete = false; }
                    if (issues.Count >= 998) { complete = false; break; }
                }
                if (issues.Count >= 998 || count > 10000) break;
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Payment currency codes could not be assessed with the supplied data and trusted list."));
        return new(complete, issues.AsReadOnly());
    }

    /// <summary>Checks invoice payment fields against selected 1.5 rules using the caller's control date.</summary>
    /// <remarks>Only unnamespaced flow 10 XML is supported. An absent currency is not assumed to be EUR; its actual currency must be established separately. Complete describes only these selected checks.</remarks>
    public static FrenchReporting15Result Check(byte[] xml, DateOnly controlDate) => Check(xml, controlDate, null);

    /// <summary>Checks selected payment fields with optional authenticated currency evidence bound to the exact XML.</summary>
    public static FrenchReporting15Result Check(byte[] xml, DateOnly controlDate, FrenchReportingTaxCurrencyEvidence? currencyEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var digest = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            var invalidCurrencyEvidence = currencyEvidence is not null && (currencyEvidence.CurrencyByGroup is null || currencyEvidence.CurrencyByGroup.Count > 10000 ||
                !string.Equals(currencyEvidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase));
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var complete = !invalidCurrencyEvidence;
            void Add(string rule, string message)
            {
                if (issues.Count >= 1000) throw new InvalidDataException();
                issues.Add(new Issue("france-reporting-1.5", "error", message, rule));
            }
            if (root.Element("TransactionsReport") is not null && root.Element("PaymentsReport") is not null)
                Add("FR-PPF-G6-29", "Transaction and payment reports must be transmitted separately.");

            var paymentReport = One(root, "PaymentsReport", true)!;
            var groups = paymentReport.Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (!invalidCurrencyEvidence && currencyEvidence?.CurrencyByGroup?.Keys.Any(key => key < 0 || key >= groups.Length) == true)
            {
                invalidCurrencyEvidence = true;
                complete = false;
            }
            void AssessField(Action check)
            {
                try { check(); }
                catch (InvalidDataException)
                {
                    complete = false;
                    if (issues.Count >= 1000) throw;
                }
            }
            var subtotalCount = 0;
            for (var index = 0; index < groups.Length; index++)
            {
                try
                {
                    var group = groups[index];
                    if (group.Name == XName.Get("Invoice"))
                    {
                        AssessField(() =>
                        {
                            var identifier = One(group, "InvoiceID", false);
                            if (identifier is null || !ValidInvoiceId(Value(identifier)))
                                Add("FR-PPF-G1-05", "The payment invoice identifier is missing or invalid.");
                        });
                        AssessField(() => CheckDate(One(group, "IssueDate", true)!, controlDate, Add));
                    }
                    var payment = One(group, "Payment", true)!;
                    AssessField(() => CheckDate(One(payment, "Date", true)!, controlDate, Add));
                    var subtotals = payment.Elements("SubTotals").Take(10001).ToArray();
                    subtotalCount += subtotals.Length;
                    if (subtotalCount > 10000) { complete = false; break; }
                    if (subtotals.Length == 0) throw new InvalidDataException();
                    foreach (var subtotal in subtotals)
                    {
                        AssessField(() =>
                        {
                            var rate = Value(One(subtotal, "TaxPercent", true)!);
                            if (!Number.IsMatch(rate) || rate.Count(c => c != '.') > 5 || !decimal.TryParse(rate, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || !Rates.Contains(parsed))
                                Add("FR-PPF-G1-24", "The payment VAT rate is not in the specified set.");
                        });
                        AssessField(() =>
                        {
                            if (invalidCurrencyEvidence) { complete = false; return; }
                            var currency = One(subtotal, "CurrencyCode", false);
                            var declaredCurrency = currency is null ? null : Value(currency);
                            string? suppliedCurrency = null;
                            currencyEvidence?.CurrencyByGroup?.TryGetValue(index, out suppliedCurrency);
                            if (declaredCurrency is not null && suppliedCurrency is not null && declaredCurrency != suppliedCurrency) complete = false;
                            else if (string.IsNullOrWhiteSpace(declaredCurrency ?? suppliedCurrency)) complete = false;
                            else if ((declaredCurrency ?? suppliedCurrency) != "EUR")
                                Add("FR-PPF-G6-27", "The declared payment amount currency must be EUR.");
                        });
                        AssessField(() =>
                        {
                            var amount = Value(One(subtotal, "Amount", true)!);
                            var dot = amount.IndexOf('.');
                            if (!Number.IsMatch(amount) || amount.Length - (dot >= 0 ? 1 : 0) > 19 || (dot >= 0 && amount.Length - dot - 1 > 6))
                                Add("FR-PPF-G7-07", "The payment amount has an invalid format or precision.");
                        });
                    }
                }
                catch (InvalidDataException)
                {
                    complete = false;
                    if (issues.Count >= 1000) break;
                }
            }
            if (!complete && issues.Count < 1000) issues.Add(new Issue("france-reporting-1.5", "information", "Some payment fields or currency evidence could not be assessed."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            if (issues.Count < 1000)
                issues.Add(new Issue("france-reporting-1.5", "information", "The selected payment checks could not be completed."));
            return new(false, issues.AsReadOnly());
        }
    }

    private static XElement? One(XElement parent, string name, bool required)
    {
        var elements = parent.Elements(name).Take(2).ToArray();
        if (elements.Length > 1 || (required && elements.Length == 0)) throw new InvalidDataException();
        return elements.SingleOrDefault();
    }

    private static string Value(XElement element)
    {
        if (element.HasElements) throw new InvalidDataException();
        return element.Value;
    }

    internal static bool ValidInvoiceId(string value) => value.Length is > 0 and <= 35 && value[0] != ' ' && value[^1] != ' ' &&
        !value.Contains("  ", StringComparison.Ordinal) && value.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '-' or '+' or '_' or '/');

    private static void CheckDate(XElement element, DateOnly controlDate, Action<string, string> add)
    {
        var text = Value(element);
        if (!DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            add("FR-PPF-G1-09", "A payment reporting date has an invalid format or calendar value.");
            return;
        }
        if (date.Year is < 2000 or > 2099) add("FR-PPF-G1-36", "A payment reporting date is outside the allowed years.");
        if (date > controlDate) add("FR-PPF-G1-07", "A payment reporting date is after the control date.");
    }
}
