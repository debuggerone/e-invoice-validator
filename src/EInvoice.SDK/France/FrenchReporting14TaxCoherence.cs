// Complements the FNFE 1.4 stylesheet where G1.53 has narrower currency scope.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchReporting14TaxCoherence
{
    internal static FrenchReporting15Result Check(byte[] xml, XmlInputLimits limits)
    {
        var issues = new List<Issue>();
        var complete = true;
        var examined = 0;
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0) return new(true, []);
            if (root.Name != XName.Get("Report") || reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            foreach (var group in groups)
            {
                var invoice = group.Name == XName.Get("Invoice");
                var currencies = group.Elements(invoice ? "CurrencyCode" : "TransactionsCurrency").Take(2).ToArray();
                var totals = invoice ? group.Elements("MonetaryTotal").Take(2).ToArray() : [group];
                var subtotals = group.Elements(invoice ? "TaxSubTotal" : "TaxSubtotal").Take(10001).ToArray();
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || totals.Length != 1 || subtotals.Length is 0 or > 10000)
                { complete = false; continue; }
                CheckSum("TaxExclusiveAmount", "TaxableAmount", true);
                if (currencies[0].Value == "EUR") CheckSum(invoice ? "TaxAmount" : "TaxTotal", invoice ? "TaxAmount" : "TaxTotal", false);
                if (examined > 10000 || issues.Count >= 998) { complete = false; break; }
                void CheckSum(string totalName, string subtotalName, bool net)
                {
                    var amounts = totals[0].Elements(totalName).Take(2).ToArray();
                    if (amounts.Length != 1 || amounts[0].HasElements || !TryAmount(amounts[0].Value, out var total)) { complete = false; return; }
                    decimal sum = 0;
                    foreach (var subtotal in subtotals)
                    {
                        if (++examined > 10000) { complete = false; return; }
                        var values = subtotal.Elements(subtotalName).Take(2).ToArray();
                        if (values.Length != 1 || values[0].HasElements || !TryAmount(values[0].Value, out var amount)) { complete = false; return; }
                        sum += amount;
                    }
                    var difference = Math.Abs(total - sum);
                    if (difference <= 0.01m) return;
                    if (net && currencies[0].Value != "EUR")
                        issues.Add(new Issue("france-reporting-1.4", "error", "The net total differs from taxable bases by more than one cent.", "FR-PPF-G1-53"));
                    else if (difference <= 0.01m * subtotals.Length)
                    {
                        // The annex allows one cent overall; the pinned stylesheet allows one cent per subtotal.
                        complete = false;
                        issues.Add(new Issue("france-reporting-1.4", "information", "The annex's one-cent tolerance and the stylesheet's per-subtotal tolerance give different results.", "FR-PPF-G1-53"));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some reporting tax comparisons are incomplete or have conflicting source tolerances.", "FR-PPF-G1-53"));
        return new(complete, issues.AsReadOnly());
    }

    private static bool TryAmount(string value, out decimal amount)
    {
        amount = 0;
        var digits = value.StartsWith('-') ? value[1..] : value;
        var dot = digits.IndexOf('.');
        if (digits.Length == 0 || dot == 0 || dot == digits.Length - 1 || digits.Count(c => c == '.') > 1 ||
            digits.Any(c => c != '.' && c is not (>= '0' and <= '9')) || value.Length - (dot >= 0 ? 1 : 0) > 19 ||
            dot >= 0 && digits.Length - dot - 1 > 2) return false;
        return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }
}
