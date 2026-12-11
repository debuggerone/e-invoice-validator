// Checks invoice identity against caller-supplied historical reporting evidence.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

public static partial class FrenchTransactionReporting15Validator
{
    /// <summary>Checks G1.42 for seller declarations using an authenticated complete set of prior accepted invoice identities.</summary>
    /// <remarks>The caller is responsible for the scope, authenticity and atomicity of the historical evidence. A null set cannot establish historical uniqueness.</remarks>
    public static FrenchReporting15Result CheckDuplicates(byte[] xml, bool? sellerDeclaration, IReadOnlyCollection<FrenchInvoiceIdentity>? priorAccepted)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var issues = new List<Issue>();
        var complete = sellerDeclaration is not null;
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            if (root.Name != XName.Get("Report")) throw new InvalidDataException();
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length != 1) throw new InvalidDataException();
            if (sellerDeclaration == true)
            {
                if (priorAccepted is null) complete = false;
                if (priorAccepted is { Count: > 100000 }) throw new InvalidDataException();
                var previous = priorAccepted is null ? new HashSet<FrenchInvoiceIdentity>() : new HashSet<FrenchInvoiceIdentity>(priorAccepted);
                var seen = new HashSet<FrenchInvoiceIdentity>();
                var invoices = reports[0].Elements("Invoice").Take(10001).ToArray();
                if (invoices.Length > 10000) throw new InvalidDataException();
                foreach (var invoice in invoices)
                {
                    var ids = invoice.Elements("ID").Take(2).ToArray();
                    var dates = invoice.Elements("IssueDate").Take(2).ToArray();
                    var sellers = invoice.Elements("Seller").Take(2).ToArray();
                    var sellerIds = sellers.Length == 1 ? sellers[0].Elements("CompanyId").Take(2).ToArray() : Array.Empty<XElement>();
                    if (ids.Length != 1 || dates.Length != 1 || sellerIds.Length != 1 || ids[0].HasElements || dates[0].HasElements || sellerIds[0].HasElements ||
                        !FrenchPaymentReporting15Validator.ValidInvoiceId(ids[0].Value) ||
                        !DateOnly.TryParseExact(dates[0].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                        (string?)sellerIds[0].Attribute("schemeId") != "0002" ||
                        !FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", sellerIds[0].Value))
                    {
                        complete = false;
                        continue;
                    }
                    var key = new FrenchInvoiceIdentity(ids[0].Value, date.Year, sellerIds[0].Value);
                    if (!seen.Add(key) || previous.Contains(key))
                        issues.Add(new Issue("france-reporting-1.5", "error", "This seller invoice identity has already been reported.", "FR-PPF-G1-42"));
                    if (issues.Count >= 998) { complete = false; break; }
                }
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.5", "information", "Seller-declaration context or complete historical invoice evidence is unavailable."));
        return new(complete, issues.AsReadOnly());
    }
}
