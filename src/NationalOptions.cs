// Shared CLI and HTTP parameters for national data that is outside ERP JSON v1.
using System.Globalization;
using EInvoice.Countries.Hungary;
using EInvoice.Countries.Italy;
using EInvoice.Erp;

internal static class NationalOptions
{
    internal static NationalInvoice Configure(NationalInvoice adapter, Func<string,string?> get)
    {
        string Need(string key) => get(key) ?? throw new ArgumentException("Missing " + key);
        return adapter switch
        {
            FatturaPa it => it.WithTransmission(new(Need("sequence"),Need("regime"),get("transmitter"),get("pec"))),
            OnlineSzamla hu => hu.WithOptions(new(Need("appearance"),
                decimal.Parse(get("exchange") ?? "1", NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture),
                get("index") is { } index ? int.Parse(index,CultureInfo.InvariantCulture) : null,
                bool.Parse(get("withoutMaster") ?? "false"))),
            _ => throw new ArgumentException("Unknown country.")
        };
    }
}
