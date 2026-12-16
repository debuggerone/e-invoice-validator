// Address syntax only. A matching VAT address does not prove registry membership.
using System.Text.RegularExpressions;

namespace EInvoice.Erp;

internal static class EuropeanVatAddress
{
    internal static bool Accepts(string country, string scheme, string value)
    {
        string? pattern = (country, scheme) switch
        {
            ("GB" or "XI", "9932") => "(?:[0-9]{9}(?:[0-9]{3})?|GD[0-4][0-9]{2}|HA[5-9][0-9]{2})",
            ("EE", "9931") => "[0-9]{9}",
            ("LV", "9939") => "[0-9]{11}",
            ("LT", "9937") => "[0-9]{9}(?:[0-9]{3})?",
            ("IE", "9935") => "(?:[0-9]{7}[A-Z]{1,2}|[0-9][A-Z+*][0-9]{5}[A-Z])",
            ("SI", "9949") => "[0-9]{8}",
            ("BA", "9924") => "[0-9]{12}",
            ("ME", "9941") => "[0-9]{8}",
            ("MK", "9942") => "[0-9]{13}",
            ("RS", "9948") => "[0-9]{9}",
            ("BG", "9926") => "[0-9]{9,10}",
            ("CY", "9928") => "[0-9]{8}[A-Z]",
            ("CZ", "9929") => "[0-9]{8,10}",
            ("SK", "9950") => "[0-9]{10}",
            ("LU", "9938") => "[0-9]{8}",
            ("MT", "9943") => "[0-9]{8}",
            ("PT", "9946") => "[0-9]{9}",
            ("AL", "9923") => "[A-Z][0-9]{8}[A-Z]",
            ("TR", "9952") => "[0-9]{10,11}",
            // The participant list assigns these schemes without a national check-digit algorithm.
            ("AD", "9922") or ("LI", "9936") or ("MC", "9940") or
            ("SM", "9951") or ("VA", "9953") => "[A-Z0-9]{4,16}",
            _ => null
        };
        if (pattern is null) return false;
        string local = value.StartsWith(country, StringComparison.Ordinal) ? value[2..] : value;
        return local.Any(char.IsAsciiDigit) && !local.All(c => c == '0') &&
            Regex.IsMatch(local, @"\A" + pattern + @"\z", RegexOptions.CultureInvariant);
    }
}
