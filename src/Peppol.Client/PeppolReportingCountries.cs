// Defines country codes used by Peppol reporting rules.

using System.Globalization;

namespace Peppol.Client;

/// <summary>
/// Uses the runtime's ISO region database plus explicitly published Peppol
/// extensions. Full globalization data must be installed; invariant mode is
/// not a substitute for the region database.
/// </summary>
internal static class PeppolReportingCountries
{
    public static bool EndUser(string? code) => IsRegion(code);
    public static bool Transaction(string? code) => code == "ZZ" || IsRegion(code);

    private static bool IsRegion(string? code)
    {
        // EUSR 1.1.4 and TSR 1.0.4 explicitly permit these additions;
        // ZZ is restricted to transaction reporting.
        if (code is "1A" or "EL" or "XI" or "XK")
            return true;
        if (code is null || code.Length != 2 || code.Any(c => c is < 'A' or > 'Z') || code == "ZZ")
            return false;
        try
        {
            var region = new RegionInfo(code);
            return string.Equals(region.TwoLetterISORegionName, code, StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
    }
}
