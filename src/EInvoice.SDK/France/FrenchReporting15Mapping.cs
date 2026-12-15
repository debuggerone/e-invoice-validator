// Maps selected 1.5 invoice values to French reporting fields without performing transmission.

using System.Globalization;
using System.Text;

namespace EInvoice.SDK.France;

/// <summary>One invoice note and its optional subject code.</summary>
public sealed record FrenchReportingNote(string? SubjectCode, string Content);

/// <summary>VAT category and exemption values for a reporting tax breakdown.</summary>
public sealed record FrenchReportingVatExemption(string Category, string? Code, string? Reason);

/// <summary>Selected deterministic mappings for French reporting flows 1 and 10.1.</summary>
public static class FrenchReporting15Mapping
{
    private static readonly HashSet<string> RequiredNoteSubjects = new(StringComparer.Ordinal) { "AAB", "BLU", "TXD" };
    private static readonly HashSet<decimal> ReportingVatRates = [0m, 10m, 13m, 20m, 8.5m, 19.6m, 2.1m, 5.5m, 7m, 20.6m, 1.05m, 0.9m, 1.75m, 9.2m, 9.6m];

    internal static bool IsAllowedReportingVatRate(decimal rate) => ReportingVatRates.Contains(rate);

    /// <summary>Checks an explicitly selected seller or buyer identifier for a French reporting flow.</summary>
    public static bool IsValidReportingPartyIdentifier(string? scheme, string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return false;
        var characters = 0;
        foreach (var _ in identifier.EnumerateRunes()) characters++;
        return scheme switch
        {
            "0002" => identifier.Length == 9 && identifier.All(c => c is >= '0' and <= '9'),
            "0223" or "0227" => characters <= 18,
            "0228" => characters is 9 or 10,
            "0229" => characters == 9,
            _ => false
        };
    }

    /// <summary>Derives a flow 10 party identifier from its selected scheme and source party facts (MAP-16).</summary>
    /// <remarks>The caller authenticates the scheme and source identity; no directory lookup is performed.</remarks>
    public static string MapReportingPartyIdentifier(string? scheme, string? legalIdentifier, string? vatIdentifier,
        string? country, string? postcode, string? legalName)
    {
        string? mapped = scheme switch
        {
            "0223" => vatIdentifier,
            "0227" => ForeignIdentifier(country, postcode, legalName),
            _ => legalIdentifier
        };
        if (!IsValidReportingPartyIdentifier(scheme, mapped))
            throw new InvalidDataException("The selected party identifier cannot be derived for its reporting scheme (MAP-16).");
        return mapped!;
    }

    private static string ForeignIdentifier(string? country, string? postcode, string? legalName)
    {
        var mappedCountry = MapCountry(country, postcode);
        if (mappedCountry is null || mappedCountry.Length != 2 || mappedCountry.Any(c => c is < 'A' or > 'Z') || string.IsNullOrWhiteSpace(legalName))
            throw new InvalidDataException("A country code and legal name are required for an outside-EU reporting identifier (MAP-16).");
        return mappedCountry + TruncateReportingText(legalName, 16);
    }

    /// <summary>Maps franchise and VAT exemption fields for the French reporting flows.</summary>
    public static FrenchReportingVatExemption MapVatExemption(string category, string? code, string? reason,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        if (category == "E" && code == FrenchInvoice15VatExemptionMapping.FranchiseCode) return new("Z", null, null);
        var hasCode = !string.IsNullOrWhiteSpace(code);
        var hasReason = !string.IsNullOrWhiteSpace(reason);
        if (hasCode && !hasReason)
        {
            if (verifiedDescriptions is null || !verifiedDescriptions.TryGetValue(code!, out var description) || string.IsNullOrWhiteSpace(description))
                throw new InvalidDataException("A verified VATEX description is required for the exemption code.");
            reason = description;
        }
        else if (!hasCode && hasReason) code = "NR";
        return new(category, code, reason);
    }

    /// <summary>Preserves the invoice identifier under the 35-character reporting limit.</summary>
    /// <remarks>BR-FR-MAP-01 was deleted in version 1.5; identifiers are not shortened.</remarks>
    public static string MapInvoiceId(string identifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        if (FrenchBoundedXml.ExceedsCharacterLimit(identifier, 35))
            throw new InvalidDataException("The reporting invoice identifier exceeds 35 characters.");
        return identifier;
    }

    /// <summary>Maps the overseas territory country codes required by French reporting flows.</summary>
    public static string? MapCountry(string? country, string? postcode) => country switch
    {
        "GP" or "MQ" or "RE" => "FR",
        "FR" when postcode?.StartsWith("973", StringComparison.Ordinal) == true => "GF",
        "FR" when postcode?.StartsWith("976", StringComparison.Ordinal) == true => "YT",
        _ => country
    };

    /// <summary>Maps delivery-based tax due-date codes to the reporting flow's invoice-date code.</summary>
    public static string? MapVatDueDateCode(string? code, string? sourceSyntax) => (code, sourceSyntax) switch
    {
        ("29", "CII") => "5",
        ("35", "UBL") => "3",
        ("29" or "35", null) => throw new InvalidDataException("The source syntax is required to map the VAT due-date code."),
        _ => code
    };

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
    public static IReadOnlyList<FrenchReportingNote> MapNotes(IEnumerable<FrenchReportingNote> notes, bool includeOtherNotes = false) =>
        MapNotes(notes, includeOtherNotes, rejectTruncation: false);

    internal static IReadOnlyList<FrenchReportingNote> MapNotes(IEnumerable<FrenchReportingNote> notes, bool includeOtherNotes, bool rejectTruncation)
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
                if (rejectTruncation && FrenchBoundedXml.ExceedsCharacterLimit(content, 1024))
                    throw new InvalidDataException("A reporting note would exceed 1024 characters (BR-FR-MAP-18).");
                result.Add(note with { Content = TruncateReportingText(content) });
            }
        }
        return result.AsReadOnly();
    }

    /// <summary>Limits a mapped reporting text to the first 1024 Unicode characters (MAP-18).</summary>
    /// <remarks>Supplementary characters count once and are never split into separate surrogate halves.</remarks>
    public static string TruncateReportingText(string value)
        => TruncateReportingText(value, 1024);

    /// <summary>Limits mapped reporting text to the requested number of Unicode characters.</summary>
    public static string TruncateReportingText(string value, int maximumCharacters)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumCharacters);
        var index = 0;
        var characters = 0;
        while (index < value.Length && characters < maximumCharacters)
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
        // Accumulate at decimal's maximum scale so large opposite components
        // may cancel without an intermediate decimal overflow or rounding.
        var result = System.Numerics.BigInteger.Zero;
        var count = 0;
        void Add(decimal amount, int sign)
        {
            if (++count > 10_000) throw new InvalidDataException("Too many item-price adjustments.");
            var bits = decimal.GetBits(amount);
            var magnitude = (System.Numerics.BigInteger)(uint)bits[0] |
                ((System.Numerics.BigInteger)(uint)bits[1] << 32) |
                ((System.Numerics.BigInteger)(uint)bits[2] << 64);
            if ((bits[3] & int.MinValue) != 0) sign = -sign;
            var scale = (bits[3] >> 16) & 0x7f;
            result += sign * magnitude * System.Numerics.BigInteger.Pow(10, 28 - scale);
        }
        foreach (var allowance in allowances) Add(allowance, 1);
        foreach (var charge in charges) Add(charge, -1);
        var digits = System.Numerics.BigInteger.Abs(result).ToString(CultureInfo.InvariantCulture).PadLeft(29, '0');
        var integer = digits[..^28];
        var fraction = digits[^28..].TrimEnd('0');
        var text = (result.Sign < 0 ? "-" : "") + integer + (fraction.Length == 0 ? "" : "." + fraction);
        if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var mapped))
            throw new InvalidDataException("The combined item-price adjustment exceeds the supported decimal range.");
        var mappedBits = decimal.GetBits(mapped);
        var mappedInteger = (System.Numerics.BigInteger)(uint)mappedBits[0] |
            ((System.Numerics.BigInteger)(uint)mappedBits[1] << 32) |
            ((System.Numerics.BigInteger)(uint)mappedBits[2] << 64);
        if ((mappedBits[3] & int.MinValue) != 0) mappedInteger = -mappedInteger;
        if (mappedInteger * System.Numerics.BigInteger.Pow(10, 28 - ((mappedBits[3] >> 16) & 0x7f)) != result)
            throw new InvalidDataException("The combined item-price adjustment cannot be represented without rounding.");
        return mapped;
    }
}
