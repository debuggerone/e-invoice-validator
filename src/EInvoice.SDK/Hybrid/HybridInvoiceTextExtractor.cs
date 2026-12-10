// Extracts conservatively labeled invoice fields from independently obtained PDF text.

using System.Globalization;
using System.Text.RegularExpressions;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Parses explicitly labeled lines from a caller-supplied independent PDF text extractor.
/// The provider must enforce its own resource limits and must not consult the embedded XML.
/// PDF text extraction may include hidden text or omit visible text; this does not establish visual equivalence.
/// </summary>
public sealed class HybridInvoiceTextExtractor : IHybridInvoiceVisualExtractor
{
    private readonly Func<byte[], string> extractText;
    private readonly CultureInfo culture;
    private static readonly Regex LineLabel = new(@"^(?:line|position)\s+(?<id>[A-Za-z0-9._-]{1,64})\s+(?<field>description|bezeichnung|quantity|menge|net amount|nettobetrag)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex TaxLabel = new(@"^(?:tax|steuer)\s+(?<category>[A-Za-z0-9]{1,3})\s+(?<rate>[0-9]{1,20}(?:[.,][0-9]{1,8})?)%?\s+(?<field>amount|betrag|basis|taxable)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly IReadOnlyDictionary<string, (string Field, string Kind)> Labels =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["invoice number"] = ("invoice.id", "text"), ["rechnungsnummer"] = ("invoice.id", "text"), ["number"] = ("invoice.id", "text"),
            ["invoice date"] = ("invoice.issueDate", "date"), ["rechnungsdatum"] = ("invoice.issueDate", "date"),
            ["due date"] = ("invoice.dueDate", "date"), ["fälligkeitsdatum"] = ("invoice.dueDate", "date"),
            ["currency"] = ("invoice.currency", "text"), ["währung"] = ("invoice.currency", "text"),
            ["seller"] = ("seller.name", "text"), ["verkäufer"] = ("seller.name", "text"),
            ["buyer"] = ("buyer.name", "text"), ["käufer"] = ("buyer.name", "text"),
            ["iban"] = ("payment.account", "text"), ["payment account"] = ("payment.account", "text"),
            ["net total"] = ("totals.net", "amount"), ["nettobetrag"] = ("totals.net", "amount"), ["net"] = ("totals.net", "amount"),
            ["tax total"] = ("totals.tax", "amount"), ["steuerbetrag"] = ("totals.tax", "amount"), ["tax"] = ("totals.tax", "amount"),
            ["gross total"] = ("totals.gross", "amount"), ["bruttobetrag"] = ("totals.gross", "amount"), ["gross"] = ("totals.gross", "amount"),
            ["amount due"] = ("totals.payable", "amount"), ["zahlbetrag"] = ("totals.payable", "amount"), ["payable"] = ("totals.payable", "amount")
        };

    public HybridInvoiceTextExtractor(Func<byte[], string> extractText, CultureInfo culture)
    {
        this.extractText = extractText ?? throw new ArgumentNullException(nameof(extractText));
        this.culture = CultureInfo.ReadOnly((CultureInfo)(culture ?? throw new ArgumentNullException(nameof(culture))).Clone());
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Extract(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var text = extractText(pdf) ?? throw new InvalidDataException("PDF text extraction returned no result.");
        if (text.Length > 10_000_000) throw new InvalidDataException("Extracted text exceeds the limit.");
        var fields = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        using var lines = new StringReader(text);
        string? line;
        var count = 0;
        while ((line = lines.ReadLine()) is not null)
        {
            if (++count > 100_000 || line.Length > 32_768) throw new InvalidDataException("Extracted text exceeds the line limit.");
            var separator = line.IndexOf(':');
            if (separator <= 0) continue;
            var label = line[..separator].Trim();
            if (!Labels.TryGetValue(label, out var definition))
            {
                var match = LineLabel.Match(label);
                if (match.Success)
                {
                    var field = match.Groups["field"].Value.ToLowerInvariant() switch
                    {
                        "description" or "bezeichnung" => "description",
                        "quantity" or "menge" => "quantity",
                        _ => "net"
                    };
                    definition = ("lineId[" + Uri.EscapeDataString(match.Groups["id"].Value) + "]." + field,
                        field == "description" ? "text" : "amount");
                }
                else
                {
                    match = TaxLabel.Match(label);
                    if (!match.Success || !decimal.TryParse(match.Groups["rate"].Value, NumberStyles.AllowDecimalPoint, culture, out var rate)) continue;
                    var field = match.Groups["field"].Value.ToLowerInvariant() is "basis" or "taxable" ? "basis" : "amount";
                    definition = ("taxKey[" + match.Groups["category"].Value.ToUpperInvariant() + ":" + rate.ToString("G29", CultureInfo.InvariantCulture) + "]." + field, "amount");
                }
            }
            var value = line[(separator + 1)..].Trim();
            if (value.Length == 0 || value.Length > 4096) continue;
            if (definition.Kind == "date")
            {
                // Ambiguous numeric dates require an explicit locale and its short-date format.
                if (!DateOnly.TryParseExact(value, culture.DateTimeFormat.ShortDatePattern, culture, DateTimeStyles.None, out var date)) continue;
                value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else if (definition.Kind == "amount")
            {
                // Reject grouping and excessive precision rather than guessing or silently rounding.
                if (value.Count(char.IsAsciiDigit) > 28 || !decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    culture, out var amount)) continue;
                value = amount.ToString(CultureInfo.InvariantCulture);
            }
            if (!fields.TryGetValue(definition.Field, out var candidates)) fields.Add(definition.Field, candidates = []);
            if (candidates.Count >= 100) throw new InvalidDataException("Too many candidates for an invoice field.");
            candidates.Add(value);
        }
        return fields.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value.AsReadOnly(), StringComparer.Ordinal);
    }
}
