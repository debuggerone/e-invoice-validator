// Checks conditional invoice fields using authenticated facts bound to a reporting document.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Independently established invoice facts. Null means the fact is unknown.</summary>
public sealed record FrenchReportingInvoiceContext(bool? DepositDateKnownAndDifferent, bool? SellerOptedForDebits, bool? VatDueDateLegallyRequired);
/// <summary>Invoice facts indexed by invoice/transaction group order and bound to the exact report SHA-256.</summary>
public sealed record FrenchReportingInvoiceContextEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingInvoiceContext> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G1.18, G1.44 and the flow 10.1 field covered by G6.11.</summary>
    /// <remarks>The caller authenticates the facts and must bind them to the exact report. Missing facts leave the corresponding checks incomplete.</remarks>
    public static FrenchReporting15Result CheckInvoiceContext(byte[] xml, DateOnly controlDate, FrenchReportingInvoiceContextEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is not null && (evidence.ByGroup is null || evidence.ByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException();
            var root = FrenchBoundedXml.Load(snapshot);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (evidence?.ByGroup.Keys.Any(key => key < 0 || key >= groups.Length || groups[key].Name != XName.Get("Invoice")) == true) complete = false;
            for (var index = 0; index < groups.Length; index++)
            {
                var invoice = groups[index];
                if (invoice.Name != XName.Get("Invoice")) continue;
                FrenchReportingInvoiceContext? context = null;
                evidence?.ByGroup.TryGetValue(index, out context);
                var types = invoice.Elements("TypeCode").Take(2).ToArray();
                if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) complete = false;
                else if (types[0].Value is "386" or "500")
                {
                    if (context?.DepositDateKnownAndDifferent is null) complete = false;
                    else if (context.DepositDateKnownAndDifferent == true)
                    {
                        var dueDates = invoice.Elements("DueDate").Take(2).ToArray();
                        if (dueDates.Length > 1 || dueDates.Any(e => e.HasElements)) complete = false;
                        else if (dueDates.Length == 0 || string.IsNullOrWhiteSpace(dueDates[0].Value))
                            issues.Add(new Issue("france-reporting-1.5", "error", "A known different advance payment date requires a due date.", "FR-PPF-G1-18"));
                    }
                }
                var taxCodes = invoice.Elements("TaxDueDateTypeCode").Take(2).ToArray();
                if (taxCodes.Length > 1 || taxCodes.Any(e => e.HasElements)) { complete = false; continue; }
                var code = taxCodes.SingleOrDefault()?.Value;
                if (context?.SellerOptedForDebits is null) complete = false;
                else if (context.SellerOptedForDebits == true && code != "5")
                    issues.Add(new Issue("france-reporting-1.5", "error", "A seller who opted for VAT on debits must indicate code 5.", "FR-PPF-G1-44"));
                if (controlDate >= new DateOnly(2026, 9, 1))
                {
                    if (context?.VatDueDateLegallyRequired is null) complete = false;
                    else if (context.VatDueDateLegallyRequired == true && string.IsNullOrWhiteSpace(code))
                        issues.Add(new Issue("france-reporting-1.5", "error", "The legally required VAT due-date code is missing.", "FR-PPF-G6-11"));
                }
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Invoice business context is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
