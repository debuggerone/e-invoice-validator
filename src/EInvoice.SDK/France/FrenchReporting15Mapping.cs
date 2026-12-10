// Maps selected 1.5 invoice values to French reporting fields without performing transmission.

using System.Globalization;

namespace EInvoice.SDK.France;

/// <summary>One invoice note and its optional subject code.</summary>
public sealed record FrenchReportingNote(string? SubjectCode, string Content);

/// <summary>Selected deterministic mappings for French reporting flows 1 and 10.1.</summary>
public static class FrenchReporting15Mapping
{
    private static readonly HashSet<string> RequiredNoteSubjects = new(StringComparer.Ordinal) { "AAB", "BLU", "TXD" };
    private static readonly HashSet<decimal> ReportingVatRates = [0m, 10m, 13m, 20m, 8.5m, 19.6m, 2.1m, 5.5m, 7m, 20.6m, 1.05m, 0.9m, 1.75m, 9.2m, 9.6m];

    internal static bool IsAllowedReportingVatRate(decimal rate) => ReportingVatRates.Contains(rate);

    /// <summary>Selects the invoice VAT amount expressed in EUR for reporting field TT-52.</summary>
    /// <remarks>No exchange rate is inferred; a non-EUR invoice requires an explicitly supplied EUR accounting-currency VAT amount.</remarks>
    public static decimal SelectReportingVatAmount(string invoiceCurrency, decimal invoiceVat, string? accountingCurrency, decimal? accountingVat)
    {
        ArgumentNullException.ThrowIfNull(invoiceCurrency);
        if (invoiceCurrency == "EUR") return invoiceVat;
        if (accountingCurrency == "EUR" && accountingVat is decimal amount) return amount;
        throw new InvalidDataException("An explicitly provided EUR VAT amount is required for reporting.");
    }

    /// <summary>Maps a bidirectional self-billed document type to the inverse purchase document type.</summary>
    /// <remarks>This maps only the type code; callers must separately construct and validate both reporting flows.</remarks>
    public static string MapBidirectionalInverseType(string selfBilledType)
    {
        ArgumentNullException.ThrowIfNull(selfBilledType);
        return selfBilledType switch
        {
            "389" => "380",
            "261" => "381",
            "501" => "393",
            "502" => "396",
            "500" => "386",
            "471" => "384",
            "473" => "472",
            _ => throw new InvalidDataException("Unsupported bidirectional self-billed document type.")
        };
    }

    /// <summary>Returns required notes separately and optionally retains other individually represented notes.</summary>
    public static IReadOnlyList<FrenchReportingNote> MapNotes(IEnumerable<FrenchReportingNote> notes, bool includeOtherNotes = false)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var result = new List<FrenchReportingNote>();
        var count = 0;
        foreach (var note in notes)
        {
            if (++count > 10_000) throw new InvalidDataException("Too many reporting notes.");
            ArgumentNullException.ThrowIfNull(note);
            ArgumentNullException.ThrowIfNull(note.Content);
            if ((note.SubjectCode is not null && RequiredNoteSubjects.Contains(note.SubjectCode)) || includeOtherNotes)
            {
                // MAP-06/MAP-07 translate the single-taxable-entity marker for
                // the reporting flow; other notes retain their original text.
                var content = note.SubjectCode == "TXD" && note.Content == "MEMBRE_ASSUJETTI_UNIQUE"
                    ? "Membre d'un assujetti unique"
                    : note.Content;
                result.Add(note with { Content = TruncateReportingText(content) });
            }
        }
        return result.AsReadOnly();
    }

    /// <summary>Limits a mapped reporting text to the first 1024 Unicode characters (MAP-18).</summary>
    /// <remarks>Supplementary characters count once and are never split into separate surrogate halves.</remarks>
    public static string TruncateReportingText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var index = 0;
        var characters = 0;
        while (index < value.Length && characters < 1024)
        {
            if (char.IsHighSurrogate(value[index]) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                index += 2;
            else
                index++;
            characters++;
        }
        return index == value.Length ? value : value[..index];
    }

    /// <summary>Maps a missing out-of-scope VAT rate to zero while preserving other rates.</summary>
    public static decimal? MapVatRate(string? categoryCode, decimal? rate) => categoryCode == "O" && rate is null ? 0m : rate;

    /// <summary>Maps a VAT rate to a permitted flow 1 or 10.1 reporting value.</summary>
    /// <remarks>The result covers the rate field only, not validation of the reporting message.</remarks>
    public static decimal MapReportingVatRate(string? categoryCode, decimal? rate)
    {
        var mapped = MapVatRate(categoryCode, rate);
        if (mapped is null || !IsAllowedReportingVatRate(mapped.Value))
            throw new InvalidDataException("The VAT rate cannot be mapped to an allowed French reporting rate.");
        return mapped.Value;
    }

    /// <summary>Converts a UBL calendar date to the compact reporting representation.</summary>
    public static string MapUblDate(string date)
    {
        ArgumentNullException.ThrowIfNull(date);
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            throw new InvalidDataException("Expected a valid UBL calendar date.");
        return value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }

    /// <summary>Subtracts item-price charges from item-price allowances; a negative result remains visible to the caller.</summary>
    public static decimal MapItemPriceAdjustment(IEnumerable<decimal> allowances, IEnumerable<decimal> charges)
    {
        ArgumentNullException.ThrowIfNull(allowances);
        ArgumentNullException.ThrowIfNull(charges);
        decimal result = 0;
        var count = 0;
        foreach (var allowance in allowances)
        {
            if (++count > 10_000) throw new InvalidDataException("Too many item-price adjustments.");
            result = checked(result + allowance);
        }
        foreach (var charge in charges)
        {
            if (++count > 10_000) throw new InvalidDataException("Too many item-price adjustments.");
            result = checked(result - charge);
        }
        return result;
    }
}
