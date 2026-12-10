// Rounds decimal amounts using the XPath midpoint rule used by EN 16931.

namespace EInvoice.SDK.Invoices;

internal static class InvoiceRounding
{
    public static decimal Round(decimal value, int scale)
    {
        var rounded = decimal.Round(value, scale, MidpointRounding.AwayFromZero);
        var unit = 1m;
        for (var i = 0; i < scale; i++) unit /= 10m;
        return value < 0 && value - rounded == unit / 2m ? rounded + unit : rounded;
    }
}
