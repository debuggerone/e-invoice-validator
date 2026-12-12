// Exact conversion of a price between two CII basis quantities.
using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchPriceBase15
{
    internal static string Rebase(XElement amount, XElement? netBase, XElement grossBase, string? billedUnit)
    {
        static (BigInteger Value, int Scale) Parts(string text)
        {
            if (text.Length is 0 or > 128) throw new InvalidDataException("A price or its basis quantity is invalid.");
            var negative = text[0] == '-';
            var digits = text[0] is '-' or '+' ? text[1..] : text;
            var point = digits.IndexOf('.');
            var scale = point < 0 ? 0 : digits.Length - point - 1;
            if (point >= 0) digits = digits.Remove(point, 1);
            if (digits.Length == 0 || digits.Any(c => c is < '0' or > '9') ||
                !BigInteger.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("A price or its basis quantity is invalid.");
            return (negative ? -value : value, scale);
        }
        var price = Parts(amount.Value);
        var net = netBase is null ? (Value: BigInteger.One, Scale: 0) : Parts(netBase.Value);
        var gross = Parts(grossBase.Value);
        var netUnit = (string?)netBase?.Attribute("unitCode") ?? billedUnit;
        var grossUnit = (string?)grossBase.Attribute("unitCode") ?? billedUnit;
        if (net.Value <= 0 || gross.Value <= 0 || netUnit != grossUnit)
            throw new InvalidDataException("The net and gross price bases cannot be compared.");
        var numerator = price.Value * gross.Value * BigInteger.Pow(10, net.Scale);
        var denominator = net.Value * BigInteger.Pow(10, price.Scale + gross.Scale);
        var divisor = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
        numerator /= divisor;
        denominator /= divisor;
        var twos = 0;
        var fives = 0;
        while (denominator % 2 == 0) { denominator /= 2; twos++; }
        while (denominator % 5 == 0) { denominator /= 5; fives++; }
        var scale = Math.Max(twos, fives);
        if (denominator != BigInteger.One)
            throw new InvalidDataException("The price base cannot be converted without precision loss.");
        var magnitude = BigInteger.Abs(numerator) * BigInteger.Pow(2, scale - twos) * BigInteger.Pow(5, scale - fives);
        var digits = magnitude.ToString(CultureInfo.InvariantCulture);
        if (scale > 0)
        {
            digits = digits.PadLeft(scale + 1, '0');
            digits = digits.Insert(digits.Length - scale, ".");
        }
        return numerator.Sign < 0 ? "-" + digits : digits;
    }
}
