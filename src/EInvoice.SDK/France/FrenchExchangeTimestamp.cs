// Parse CDAR format 204 and reporting timestamps identically across runtime versions and operating systems.
using System.Globalization;

namespace EInvoice.SDK.France;

internal static class FrenchExchangeTimestamp
{
    internal static bool TryParse(string? value, out DateTime timestamp)
    {
        timestamp = default;
        // Reject end-of-day and leap-second normalization before calendar parsing.
        return value is { Length: 14 } && value.All(char.IsAsciiDigit) &&
            (value[8] < '2' || value[8] == '2' && value[9] <= '3') &&
            value[10] <= '5' && value[12] <= '5' &&
            DateTime.TryParseExact(value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);
    }
}
