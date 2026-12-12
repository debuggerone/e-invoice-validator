using System.Globalization;
using System.Numerics;

namespace EInvoice.SDK.France;

// The .NET decimal parser may round long source fractions instead of rejecting them.
internal static class FrenchReportingExactDecimal
{
    internal static decimal Parse(string text)
    {
        if (text.Length is 0 or > 128 ||
            !decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("A reporting price or adjustment is not an expressible decimal.");
        var negative = text[0] == '-';
        var digits = text[0] is '-' or '+' ? text[1..] : text;
        var point = digits.IndexOf('.');
        var scale = point < 0 ? 0 : digits.Length - point - 1;
        if (point >= 0) digits = digits.Remove(point, 1);
        if (digits.Length == 0 || digits.Any(c => c is < '0' or > '9') ||
            !BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var source))
            throw new InvalidDataException("A reporting price or adjustment is not an expressible decimal.");
        if (negative) source = -source;
        var bits = decimal.GetBits(value);
        var parsed = (BigInteger)(uint)bits[0] | ((BigInteger)(uint)bits[1] << 32) | ((BigInteger)(uint)bits[2] << 64);
        if ((bits[3] & int.MinValue) != 0) parsed = -parsed;
        var parsedScale = (bits[3] >> 16) & 0x7f;
        if (source * BigInteger.Pow(10, parsedScale) != parsed * BigInteger.Pow(10, scale))
            throw new InvalidDataException("A reporting price or adjustment cannot be represented without rounding.");
        return value;
    }
}
