// Checks tax-breakdown arithmetic in French flow 10.1 and 10.3 reports.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected transaction-reporting arithmetic; this is not complete report validation.</summary>
public static partial class FrenchTransactionReporting15Validator
{
    private static readonly HashSet<string> InvoiceTypes = new(StringComparer.Ordinal)
    {
        "380", "389", "393", "501", "386", "500", "384", "471", "472", "473", "261", "381", "396", "502", "503"
    };
    private static readonly HashSet<string> ReportingFrameworks = new(StringComparer.Ordinal)
    {
        "B1", "S1", "M1", "B2", "S2", "M2", "B4", "S4", "M4", "S5", "S6", "B7", "S7"
    };

    internal static bool IsSupportedInvoiceType(string? type) => type is not null && InvoiceTypes.Contains(type);
    internal static bool IsSupportedReportingFramework(string? framework) => framework is not null && ReportingFrameworks.Contains(framework);

    public static FrenchReporting15Result Check(byte[] xml) => Check(xml, null);

    internal static FrenchReporting15Result Check(byte[] xml, IReadOnlyDictionary<int, string>? boundTaxCurrencies)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            if (root.Elements("PaymentsReport").Any())
                issues.Add(new Issue("france-reporting-1.5", "error", "Transaction and payment reports require separate transmissions.", "FR-PPF-G6-29"));
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            var count = 0;
            for (var index = 0; index < groups.Length; index++)
            {
                var group = groups[index];
                var invoice = group.Name == XName.Get("Invoice");
                if (!invoice && !CheckTransactionCategory(group, issues)) complete = false;
                if (invoice && !CheckPrices(group, issues)) complete = false;
                if (invoice && !CheckBuyer(group, issues)) complete = false;
                if (invoice && !CheckPartyIdentifiers(group, issues)) complete = false;
                if (invoice && !CheckInvoiceIdentifiers(group, issues)) complete = false;
                if (invoice && !CheckInvoiceType(group, issues)) complete = false;
                if (invoice && !CheckFramework(group, issues)) complete = false;
                if (invoice && !CheckFrameworkType(group, issues)) complete = false;
                if (issues.Count >= 998) { complete = false; break; }
                var totals = invoice ? group.Elements("MonetaryTotal").Take(2).ToArray() : new[] { group };
                var subtotals = group.Elements(invoice ? "TaxSubTotal" : "TaxSubtotal").Take(10001).ToArray();
                count += subtotals.Length;
                if (!CheckRates(group, subtotals, invoice, issues)) complete = false;
                if (subtotals.Length == 0 || count > 10000) { complete = false; continue; }
                if (invoice && !CheckExemptions(subtotals, issues)) complete = false;
                if (issues.Count >= 998) { complete = false; break; }
                if (totals.Length != 1) { complete = false; continue; }
                var currencyElements = group.Elements(invoice ? "CurrencyCode" : "TransactionsCurrency").Take(2).ToArray();
                var currency = currencyElements.Length == 1 && !currencyElements[0].HasElements ? currencyElements[0].Value : null;
                if (string.IsNullOrWhiteSpace(currency)) complete = false;
                if (TryAmount(totals[0], "TaxExclusiveAmount", out var net) && TrySum(subtotals, "TaxableAmount", out var taxable))
                {
                    if (Math.Abs(checked(net - taxable)) > 0.01m)
                        issues.Add(new Issue("france-reporting-1.5", "error", "Taxable amounts do not match the transaction net total.", "FR-PPF-G1-53"));
                }
                else complete = false;
                var taxName = invoice ? "TaxAmount" : "TaxTotal";
                // The annex limits the VAT-total comparison to EUR invoices or transactions.
                if (currency == "EUR")
                {
                    if (!TryAmount(totals[0], taxName, out var totalTax) || !TrySum(subtotals, taxName, out var breakdownTax))
                        complete = false;
                    else if ((string?)totals[0].Element(taxName)!.Attribute("CurrencyCode") is not (null or "EUR") ||
                        boundTaxCurrencies is not null && boundTaxCurrencies.TryGetValue(index, out var supplied) && supplied != "EUR") complete = false;
                    else if (Math.Abs(checked(totalTax - breakdownTax)) > 0.01m)
                        issues.Add(new Issue("france-reporting-1.5", "error", "VAT breakdown amounts do not match the EUR tax total.", "FR-PPF-G1-53"));
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException)
        {
            complete = false;
        }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Some reporting fields or arithmetic could not be assessed."));
        return new(complete, issues.AsReadOnly());
    }

    private static bool CheckTransactionCategory(XElement transaction, List<Issue> issues)
    {
        var categories = transaction.Elements("CategoryCode").Take(2).ToArray();
        if (categories.Length > 1 || categories.Any(category => category.HasElements)) return false;
        if (categories.Length == 0 || categories[0].Value is not ("TLB1" or "TPS1" or "TNT1" or "TMA1"))
            issues.Add(new Issue("france-reporting-1.5", "error", "The aggregate transaction category is missing or not permitted.", "FR-PPF-G1-68"));
        return true;
    }

    private static bool CheckRates(XElement group, XElement[] subtotals, bool invoice, List<Issue> issues)
    {
        var complete = true;
        var rateParents = invoice
            ? subtotals.SelectMany(s => s.Elements("TaxCategory")).Select(c => (Parent: c, Name: "Percent", Required: true))
                .Concat(group.Elements("AllowanceCharge").Select(a => (Parent: a, Name: "TaxPercent", Required: false)))
            : subtotals.Select(s => (Parent: s, Name: "TaxPercent", Required: true));
        var examined = 0;
        foreach (var (parent, name, required) in rateParents)
        {
            if (++examined > 10000 || issues.Count >= 998) return false;
            var rates = parent.Elements(name).Take(2).ToArray();
            if (rates.Length > 1 || rates.Any(r => r.HasElements)) { complete = false; continue; }
            if (rates.Length == 0 && !required) continue;
            var value = rates.Length == 1 ? rates[0].Value : "";
            var dot = value.IndexOf('.');
            if (value.Length == 0 || dot == 0 || dot == value.Length - 1 || value.Count(c => c == '.') > 1 ||
                value.Count(c => c != '.') > 5 || value.Any(c => c != '.' && c is not (>= '0' and <= '9')) ||
                !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ||
                !FrenchReporting15Mapping.IsAllowedReportingVatRate(rate))
                issues.Add(new Issue("france-reporting-1.5", "error", "The reporting VAT rate is missing or not permitted.", "FR-PPF-G1-24"));
        }
        return complete;
    }

    private static bool CheckFrameworkType(XElement invoice, List<Issue> issues)
    {
        var types = invoice.Elements("TypeCode").Take(2).ToArray();
        var processes = invoice.Elements("BusinessProcess").Take(2).ToArray();
        if (types.Length != 1 || types[0].HasElements || processes.Length != 1) return false;
        var ids = processes[0].Elements("ID").Take(2).ToArray();
        if (ids.Length != 1 || ids[0].HasElements) return false;
        if (ids[0].Value is "B4" or "S4" or "M4" && types[0].Value is "386" or "500" or "503")
            issues.Add(new Issue("france-reporting-1.5", "error", "A final invoice framework cannot be combined with an advance invoice or advance credit type.", "FR-PPF-G1-60"));
        return true;
    }

    private static bool CheckFramework(XElement invoice, List<Issue> issues)
    {
        var processes = invoice.Elements("BusinessProcess").Take(2).ToArray();
        if (processes.Length > 1) return false;
        var identifiers = processes.Length == 0 ? Array.Empty<XElement>() : processes[0].Elements("ID").Take(2).ToArray();
        if (identifiers.Length > 1 || identifiers.Any(id => id.HasElements)) return false;
        if (identifiers.Length == 0 || !IsSupportedReportingFramework(identifiers[0].Value))
            issues.Add(new Issue("france-reporting-1.5", "error", "The invoice reporting framework is missing or not permitted.", "FR-PPF-G1-02"));
        return true;
    }

    private static bool CheckInvoiceType(XElement invoice, List<Issue> issues)
    {
        var types = invoice.Elements("TypeCode").Take(2).ToArray();
        if (types.Length > 1 || types.Any(t => t.HasElements)) return false;
        if (types.Length == 0 || !IsSupportedInvoiceType(types[0].Value))
            issues.Add(new Issue("france-reporting-1.5", "error", "The invoice type is missing or not permitted in reporting.", "FR-PPF-G1-01"));
        return true;
    }

    private static bool CheckInvoiceIdentifiers(XElement invoice, List<Issue> issues)
    {
        var complete = true;
        var ids = invoice.Elements("ID").Take(2).ToArray();
        if (ids.Length > 1 || ids.Any(id => id.HasElements)) complete = false;
        else if (ids.Length == 0 || !FrenchPaymentReporting15Validator.ValidInvoiceId(ids[0].Value))
            issues.Add(new Issue("france-reporting-1.5", "error", "The reporting invoice identifier is missing or invalid.", "FR-PPF-G1-05"));
        var references = invoice.Elements("ReferencedDocument").Concat(invoice.Elements("Line").Elements("ReferencedDocument")).Take(10001).ToArray();
        if (references.Length > 10000) return false;
        foreach (var reference in references)
        {
            var referenceIds = reference.Elements("ID").Take(2).ToArray();
            if (referenceIds.Length > 1 || referenceIds.Any(id => id.HasElements)) { complete = false; continue; }
            if (referenceIds.Length == 0 || !FrenchPaymentReporting15Validator.ValidInvoiceId(referenceIds[0].Value))
                issues.Add(new Issue("france-reporting-1.5", "error", "A reporting invoice reference identifier is missing or invalid.", "FR-PPF-G1-05"));
            if (issues.Count >= 998) return false;
        }
        return complete;
    }

    private static bool CheckBuyer(XElement invoice, List<Issue> issues)
    {
        var buyers = invoice.Elements("Buyer").Take(2).ToArray();
        if (buyers.Length > 1) return false;
        var ids = buyers.Length == 0 ? Array.Empty<XElement>() : buyers[0].Elements("CompanyId").Take(2).ToArray();
        if (ids.Length > 1 || ids.Any(id => id.HasElements)) return false;
        if (ids.Length == 0 || string.IsNullOrWhiteSpace(ids[0].Value))
        {
            issues.Add(new Issue("france-reporting-1.5", "error", "Invoice reporting requires the buyer's identifier.", "FR-PPF-G6-28"));
            return true;
        }
        return true;
    }

    private static bool CheckPartyIdentifiers(XElement invoice, List<Issue> issues)
    {
        var complete = true;
        foreach (var name in new[] { "Seller", "Buyer" })
        {
            var parties = invoice.Elements(name).Take(2).ToArray();
            if (parties.Length != 1) { complete = false; continue; }
            var identifiers = parties[0].Elements("CompanyId").Take(2).ToArray();
            if (identifiers.Length != 1 || identifiers[0].HasElements || string.IsNullOrWhiteSpace(identifiers[0].Value) ||
                identifiers[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("schemeId")))
            {
                complete = false;
                continue;
            }
            var id = identifiers[0];
            var scheme = (string?)id.Attribute("schemeId");
            if (!FrenchReporting15Mapping.IsValidReportingPartyIdentifier(scheme, id.Value))
                issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} identifier or its scheme is invalid for invoice reporting.", "FR-PPF-G2-19"));
            if (scheme is "0002" or "0223")
            {
                var registrations = parties[0].Elements("TaxRegistrationId").Take(2).ToArray();
                if (registrations.Length > 1 || registrations.Any(r => r.HasElements ||
                    r.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("qualifyingId"))))
                { complete = false; continue; }
                if (registrations.Length == 0 || string.IsNullOrWhiteSpace(registrations[0].Value) ||
                    (string?)registrations[0].Attribute("qualifyingId") != "VAT")
                    issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} requires a VAT-qualified tax identifier.", "FR-PPF-G2-33"));
                else if (scheme == "0223" && id.Value != registrations[0].Value)
                    issues.Add(new Issue("france-reporting-1.5", "error", $"The {name.ToLowerInvariant()} EU identifier must match its VAT identifier.", "FR-PPF-G2-19"));
            }
        }
        return complete;
    }

    private static bool CheckExemptions(IEnumerable<XElement> subtotals, List<Issue> issues)
    {
        var complete = true;
        foreach (var subtotal in subtotals)
        {
            var categories = subtotal.Elements("TaxCategory").Take(2).ToArray();
            if (categories.Length != 1) { complete = false; continue; }
            var codes = categories[0].Elements("Code").Take(2).ToArray();
            if (codes.Length != 1 || codes[0].HasElements || string.IsNullOrWhiteSpace(codes[0].Value)) { complete = false; continue; }
            if (codes[0].Value != "E") continue;
            var reasons = categories[0].Elements("TaxExemptionReason").Take(2).ToArray();
            var reasonCodes = categories[0].Elements("TaxExemptionReasonCode").Take(2).ToArray();
            var (text, code) = FrenchInvoice15VatExemptionMapping.ReasonPresence(reasons, reasonCodes, requireBoth: true);
            if (text is null || code is null) complete = false;
            if (text == false || code == false)
                issues.Add(new Issue("france-reporting-1.5", "error", "An exempt tax breakdown requires both a reason and a reason code.", "FR-PPF-G1-40"));
            if (issues.Count >= 998) return false;
        }
        return complete;
    }

    private static bool CheckPrices(XElement invoice, List<Issue> issues)
    {
        var complete = true;
        var lines = invoice.Elements("Line").Take(10001).ToArray();
        if (lines.Length > 10000) return false;
        foreach (var line in lines)
        {
            var prices = line.Elements("Price").Take(2).ToArray();
            if (prices.Length > 1) { complete = false; continue; }
            // G1.55 applies only when both gross price and adjustment are present.
            if (prices.Length == 0) continue;
            var gross = prices[0].Elements("AllowanceChargeBaseAmount").Take(2).ToArray();
            var adjustments = prices[0].Elements("AllowanceChargeAmount").Take(2).ToArray();
            if (gross.Length > 1 || adjustments.Length > 1) { complete = false; continue; }
            if (gross.Length == 0 || adjustments.Length == 0) continue;
            if (!TryAmount(prices[0], "PriceAmount", out var net, 6) ||
                !TryAmount(prices[0], "AllowanceChargeBaseAmount", out var basePrice, 6) ||
                !TryAmount(prices[0], "AllowanceChargeAmount", out var adjustment, 6))
            {
                complete = false;
                continue;
            }
            if (Math.Abs(checked(basePrice - adjustment - net)) > 0.01m)
                issues.Add(new Issue("france-reporting-1.5", "error", "Gross price less the adjustment does not match the net price.", "FR-PPF-G1-55"));
            if (issues.Count >= 998) return false;
        }
        return complete;
    }

    private static bool TryAmount(XElement parent, string name, out decimal amount, int maxFraction = 2)
    {
        var nodes = parent.Elements(name).Take(2).ToArray();
        amount = 0;
        if (nodes.Length != 1 || nodes[0].HasElements) return false;
        return TryNumeric(nodes[0].Value, maxFraction, out amount);
    }

    private static bool TryNumeric(string value, int maxFraction, out decimal amount)
    {
        amount = 0;
        var digits = value.StartsWith('-') ? value[1..] : value;
        var dot = digits.IndexOf('.');
        if (digits.Length == 0 || dot == 0 || dot == digits.Length - 1 ||
            digits.Count(c => c == '.') > 1 || value.Length - (dot >= 0 ? 1 : 0) > 19 ||
            digits.Any(c => c != '.' && c is not (>= '0' and <= '9')) ||
            (dot >= 0 && digits.Length - dot - 1 > maxFraction)) return false;
        return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static bool TrySum(IEnumerable<XElement> nodes, string name, out decimal sum)
    {
        sum = 0m;
        foreach (var node in nodes)
        {
            if (!TryAmount(node, name, out var amount)) return false;
            sum = checked(sum + amount);
        }
        return true;
    }
}
