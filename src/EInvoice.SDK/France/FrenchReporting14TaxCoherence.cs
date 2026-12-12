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
                if (totals.Length != 1 || subtotals.Length is 0 or > 10000)
                { complete = false; continue; }
                // The annex's taxable-base sum does not depend on the invoice
                // currency; retain that finding even when currency is ambiguous.
                CheckSum("TaxExclusiveAmount", "TaxableAmount", true);
                if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value))
                    complete = false;
                else if (currencies[0].Value == "EUR")
                    CheckSum(invoice ? "TaxAmount" : "TaxTotal", invoice ? "TaxAmount" : "TaxTotal", false);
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
                    if (net && (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)))
                    {
                        // The stylesheet's currency-dependent tolerance is unresolved.
                        complete = false;
                        issues.Add(new Issue("france-reporting-1.4", "information", "The net total differs from taxable bases by more than the annex tolerance; currency is needed to reconcile the stylesheet.", "FR-PPF-G1-53"));
                    }
                    else if (net && currencies[0].Value != "EUR")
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

    // The pinned XSLT uses binary number() arithmetic; only a uniquely mapped
    // G1.53 assertion can be reconciled against the annex's exact decimal limit.
    internal static bool AnnexAllows(XElement root, XElement assertion)
    {
        try
        {
            var text = assertion.Element(XName.Get("text", "http://purl.oclc.org/dsdl/svrl"))?.Value;
            var test = (string?)assertion.Attribute("test");
            var location = (string?)assertion.Attribute("location");
            if (text?.StartsWith("[G1.53]", StringComparison.Ordinal) != true || test is null || location is null || location.Length > 200) return false;
            var net = test.Contains("$totalHT", StringComparison.Ordinal) && test.Contains("$sommeBasesHT", StringComparison.Ordinal);
            var tax = test.Contains("$totalTVA", StringComparison.Ordinal) && test.Contains("$sommeTVA", StringComparison.Ordinal);
            if (net == tax) return false;
            var match = System.Text.RegularExpressions.Regex.Match(location, @"^/Report\[1\]/TransactionsReport\[1\]/(Invoice|Transactions)\[([1-9][0-9]{0,4})\]$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (!match.Success || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index > 10000) return false;
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (root.Name != XName.Get("Report") || reports.Length != 1) return false;
            var group = reports[0].Elements(match.Groups[1].Value).Skip(index - 1).FirstOrDefault();
            if (group is null) return false;
            var invoice = group.Name == XName.Get("Invoice");
            var currency = group.Elements(invoice ? "CurrencyCode" : "TransactionsCurrency").Take(2).ToArray();
            if (currency.Length != 1 || currency[0].HasElements || currency[0].Value != "EUR") return false;
            var totals = invoice ? group.Elements("MonetaryTotal").Take(2).ToArray() : [group];
            if (totals.Length != 1) return false;
            var totalName = net ? "TaxExclusiveAmount" : invoice ? "TaxAmount" : "TaxTotal";
            var subtotalName = net ? "TaxableAmount" : invoice ? "TaxAmount" : "TaxTotal";
            var total = totals[0].Elements(totalName).Take(2).ToArray();
            var subtotals = group.Elements(invoice ? "TaxSubTotal" : "TaxSubtotal").Take(10001).ToArray();
            if (total.Length != 1 || total[0].HasElements || !TryAmount(total[0].Value, out var declared) || subtotals.Length is 0 or > 10000) return false;
            decimal sum = 0;
            foreach (var subtotal in subtotals)
            {
                var amounts = subtotal.Elements(subtotalName).Take(2).ToArray();
                if (amounts.Length != 1 || amounts[0].HasElements || !TryAmount(amounts[0].Value, out var amount)) return false;
                sum += amount;
            }
            return Math.Abs(declared - sum) <= 0.01m;
        }
        catch (OverflowException) { return false; }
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
