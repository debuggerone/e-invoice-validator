// Shared CLI and HTTP parameters for national data that is outside ERP JSON v1.
using System.Globalization;
using EInvoice.Countries.Austria;
using EInvoice.Countries.Netherlands;
using EInvoice.Countries.Belgium;
using EInvoice.Countries.Denmark;
using EInvoice.Countries.Norway;

using EInvoice.Countries.Hungary;
using EInvoice.Countries.Italy;
using EInvoice.Countries.Spain;
using EInvoice.Countries.Romania;
using EInvoice.Erp;

internal static class NationalOptions
{
    internal static IEnumerable<string> RegionNames =>
        new[] { "netherlands", "belgium", "denmark", "norway" }.Concat(EuropeanBilling.Routes.Keys)
            .Concat(InternationalBilling.Routes.Keys);

    internal static bool IsRegional(string command) =>
        command is "oioubl" or "netherlands" or "belgium" or "denmark" or "norway" ||
        EuropeanBilling.Routes.ContainsKey(command) || InternationalBilling.Routes.ContainsKey(command);

    internal static PeppolCountry? Region(string command) => command switch
    {
        "netherlands" => new DutchBilling(),
        "belgium" => new BelgianBilling(),
        "denmark" => new DanishBilling(),
        "norway" => new NorwegianBilling(),
        _ => (PeppolCountry?)EuropeanBilling.Routes.GetValueOrDefault(command) ??
             InternationalBilling.Routes.GetValueOrDefault(command)
    };

    internal static NationalInvoice Configure(NationalInvoice adapter, Func<string,string?> get)
    {
        string Need(string key) => get(key) ?? throw new ArgumentException("Missing " + key);
        return adapter switch
        {
            EbInterface at => at,
            RoFactura ro => ro,
            Facturae es => es.WithOptions(new SpanishOptions(
                get("office") != null || get("manager") != null || get("unit") != null ?
                    new Dir3(Need("office"),Need("manager"),Need("unit")) : null,
                get("reason") != null || get("method") != null || get("start") != null || get("end") != null ?
                    new SpanishCorrection(Need("reason"),Need("method"),
                        DateOnly.ParseExact(Need("start"),"yyyy-MM-dd",CultureInfo.InvariantCulture),
                        DateOnly.ParseExact(Need("end"),"yyyy-MM-dd",CultureInfo.InvariantCulture)) : null,
                get("language") ?? "es")),
            FatturaPa it => it.WithTransmission(new(Need("sequence"),Need("regime"),get("transmitter"),get("pec"))),
            OnlineSzamla hu => hu.WithOptions(new(Need("appearance"),
                decimal.Parse(get("exchange") ?? "1", NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture),
                get("index") is { } index ? int.Parse(index,CultureInfo.InvariantCulture) : null,
                bool.Parse(get("withoutMaster") ?? "false"))),
            _ => throw new ArgumentException("Unknown country.")
        };
    }
}
