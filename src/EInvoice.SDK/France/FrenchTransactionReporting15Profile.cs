// Checks reporting profile mapping against independently supplied source-invoice facts.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Source invoice profile; null explicitly means that no source profile was supplied.</summary>
public sealed record FrenchReportingSourceProfile(string? InvoiceProfileId);
/// <summary>Source-profile facts indexed by invoice/transaction group and bound to the exact report.</summary>
public sealed record FrenchReportingProfileEvidence(string InputSha256, IReadOnlyDictionary<int, FrenchReportingSourceProfile> ByGroup);

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks S1.12 using authenticated source-profile context bound to the report.</summary>
    public static FrenchReporting15Result CheckSourceProfiles(byte[] xml, FrenchReportingProfileEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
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
                if (groups[index].Name != XName.Get("Invoice")) continue;
                FrenchReportingSourceProfile? source = null;
                evidence?.ByGroup.TryGetValue(index, out source);
                if (source is null || source.InvoiceProfileId is not null && string.IsNullOrWhiteSpace(source.InvoiceProfileId)) { complete = false; continue; }
                var processes = groups[index].Elements("BusinessProcess").Take(2).ToArray();
                var types = processes.Length == 1 ? processes[0].Elements("TypeID").Take(2).ToArray() : Array.Empty<XElement>();
                if (processes.Length > 1 || types.Length > 1 || types.Any(t => t.HasElements)) { complete = false; continue; }
                var expected = source.InvoiceProfileId ?? "urn.cpro.gouv.fr:1p0:ereporting";
                if (types.Length == 0 || types[0].Value != expected)
                    issues.Add(new Issue("france-reporting-1.5", "error", "The reporting profile does not match the source profile or required default.", "FR-PPF-S1-12"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Source profile context is missing, ambiguous or does not match the report."));
        return new(complete, issues.AsReadOnly());
    }
}
