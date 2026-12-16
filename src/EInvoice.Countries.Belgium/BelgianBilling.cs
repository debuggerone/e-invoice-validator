// CBE/KBO enterprise numbers retain their leading zero or one and two check digits.
using EInvoice.Erp;

namespace EInvoice.Countries.Belgium;

public sealed class BelgianBilling() : PeppolCountry("BE")
{
    public override bool SupportsEndpoint(string scheme, string value) =>
        scheme == "0208" && Digits(value,10) && value[0] is '0' or '1' &&
        97 - int.Parse(value[..8],System.Globalization.CultureInfo.InvariantCulture) % 97 ==
            int.Parse(value[8..],System.Globalization.CultureInfo.InvariantCulture);
}
