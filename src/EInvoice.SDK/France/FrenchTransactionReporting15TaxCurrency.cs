// Checks tax-total currency using explicit evidence tied to the exact report bytes.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated tax-total currencies indexed by zero-based invoice/transaction order.</summary>
public sealed record FrenchReportingTaxCurrencyEvidence(string InputSha256, IReadOnlyDictionary<int, string> CurrencyByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G6.23 using explicit currency evidence bound to the exact report snapshot.</summary>
    public static FrenchReporting15Result CheckTaxCurrency(byte[] xml, FrenchReportingTaxCurrencyEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var digest = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (evidence is not null && (!string.Equals(evidence.InputSha256, digest, StringComparison.OrdinalIgnoreCase) ||
                evidence.CurrencyByGroup is null || evidence.CurrencyByGroup.Count > 10000))
            {
                complete = false;
                evidence = null;
            }
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (evidence?.CurrencyByGroup.Keys.Any(key => key < 0 || key >= groups.Length) == true) complete = false;
            for (var index = 0; index < groups.Length; index++)
            {
                var group = groups[index];
                var invoice = group.Name == XName.Get("Invoice");
                var totals = invoice ? group.Elements("MonetaryTotal").Take(2).ToArray() : new[] { group };
                if (totals.Length != 1) { complete = false; continue; }
                var amounts = totals[0].Elements(invoice ? "TaxAmount" : "TaxTotal").Take(2).ToArray();
                if (amounts.Length != 1 || amounts[0].HasElements ||
                    amounts[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "CurrencyCode"))
                { complete = false; continue; }
                if (!TryNumeric(amounts[0].Value, 2, out _)) complete = false;
                var embedded = (string?)amounts[0].Attribute("CurrencyCode");
                string? supplied = null;
                if (evidence?.CurrencyByGroup.TryGetValue(index, out supplied) == true &&
                    (supplied is not { Length: 3 } || supplied.Any(character => character is < 'A' or > 'Z')))
                { complete = false; continue; }
                if (embedded is not null && supplied is not null && !string.Equals(embedded, supplied, StringComparison.Ordinal)) { complete = false; continue; }
                var currency = supplied ?? embedded;
                if (string.IsNullOrWhiteSpace(currency)) { complete = false; continue; }
                if (currency != "EUR")
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting tax total must be expressed in euros.", "FR-PPF-G6-23"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Tax-total currency evidence is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
