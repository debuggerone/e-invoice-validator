// Polish identity and accounting controls applied after the official schema.
using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.Countries.Poland;

public sealed partial class Fa3
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly (string Key, string Rate, string Category, decimal? Percent)[] Rates =
    [
        ("1", "23", "S", 23), ("1", "22", "S", 22), ("2", "8", "S", 8), ("2", "7", "S", 7),
        ("3", "5", "S", 5), ("4", "4", "S", 4), ("6_1", "0 KR", "Z", 0), ("6_2", "0 WDT", "K", 0),
        ("6_3", "0 EX", "G", 0), ("7", "zw", "E", 0), ("8", "np I", "O", null),
        ("9", "np II", "O", null), ("10", "oo", "AE", 0)
    ];

    public static bool IsNip(string? nip)
    {
        if (nip is not { Length: 10 } || !nip.All(char.IsAsciiDigit) || nip == "0000000000") return false;
        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        return weights.Select((w, i) => w * (nip[i] - '0')).Sum() % 11 == nip[9] - '0';
    }

    private static decimal Number(string value) => decimal.Parse(value,
        NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Inv);

    private static void CheckBusiness(XElement root, List<Fa3Finding> errors)
    {
        void Error(string rule, string path, string reason)
        {
            if (errors.Count < 100) errors.Add(new("PL-" + rule, "/Faktura/" + path, reason));
        }

        foreach (var party in root.Elements().Where(e => e.Name.LocalName.StartsWith("Podmiot", StringComparison.Ordinal)))
        {
            var nip = party.Element(N + "DaneIdentyfikacyjne")?.Element(N + "NIP");
            if (nip != null && !IsNip(nip.Value))
                Error("NIP", party.Name.LocalName + "/DaneIdentyfikacyjne/NIP", "Invalid Polish NIP checksum.");
        }
        var fa = root.Element(N + "Fa")!;
        var kind = fa.Element(N + "RodzajFaktury")!.Value;
        if (string.IsNullOrWhiteSpace((string?)fa.Element(N + "P_2")))
            Error("NUMBER", "Fa/P_2", "An invoice number is required.");
        if (kind.StartsWith("KOR", StringComparison.Ordinal) && !fa.Elements(N + "DaneFaKorygowanej").Any())
            Error("CORRECTION", "Fa/DaneFaKorygowanej", "Supply the corrected document reference.");
        foreach (var reference in fa.Elements(N + "DaneFaKorygowanej"))
        {
            if ((DateTime)reference.Element(N + "DataWystFaKorygowanej")! > (DateTime)fa.Element(N + "P_1")!)
                Error("DATE", "Fa/DaneFaKorygowanej", "A correction cannot predate its source.");
        }
        var rows = fa.Elements(N + "FaWiersz").ToArray();
        var ids = new HashSet<(int Number, bool BeforeCorrection)>();
        var byRate = new Dictionary<string, decimal>();
        bool ordinary = kind == "VAT" && rows.Length > 0;
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var path = $"Fa/FaWiersz[{i + 1}]/";
            // A correction can carry both states of the same numbered line.
            bool before = kind.StartsWith("KOR", StringComparison.Ordinal) && (string?)row.Element(N + "StanPrzed") == "1";
            if (!ids.Add(((int)row.Element(N + "NrWierszaFa")!, before)))
                Error("LINE-ID", path + "NrWierszaFa", "Duplicate invoice line number.");
            var rate = Rates.FirstOrDefault(x => x.Rate == (string?)row.Element(N + "P_12"));
            if (rate.Key == null || row.Element(N + "P_11") is not { } amount)
            {
                ordinary = false;
                continue;
            }
            var net = Number(amount.Value);
            byRate[rate.Key] = byRate.GetValueOrDefault(rate.Key) + net;
            if (kind == "VAT" && row.Element(N + "P_8B") is { } qty && row.Element(N + "P_9A") is { } price)
            {
                decimal expected = Number(qty.Value) * (Number(price.Value) - ((decimal?)row.Element(N + "P_10") ?? 0));
                if (Math.Abs(expected - net) > 0.01m)
                    Error("LINE-NET", path + "P_11", "Reconcile quantity, net unit price and discount.");
            }
        }
        if (!ordinary || fa.Element(N + "P_13_5") != null || fa.Element(N + "P_13_11") != null) return;
        decimal total = 0;
        foreach (var key in Rates.Select(x => x.Key).Distinct())
        {
            var net = (decimal?)fa.Element(N + "P_13_" + key);
            var vat = (decimal?)fa.Element(N + "P_14_" + key) ?? 0;
            if ((net ?? 0) != byRate.GetValueOrDefault(key) || net == null && byRate.ContainsKey(key))
                Error("TAX-BASE", "Fa/P_13_" + key, "Taxable amount differs from the sum of invoice rows.");
            if (key is "1" or "2" or "3" or "4" && net != null)
            {
                var group = rows.Where(r => Rates.Any(x => x.Key == key && x.Rate == (string?)r.Element(N + "P_12"))).ToArray();
                var taxes = group.Select(r => Number(r.Element(N + "P_11")!.Value) * Number(r.Element(N + "P_12")!.Value) / 100).ToArray();
                if (vat != Math.Round(taxes.Sum(), 2, MidpointRounding.AwayFromZero) &&
                    vat != taxes.Sum(x => Math.Round(x, 2, MidpointRounding.AwayFromZero)))
                    Error("VAT", "Fa/P_14_" + key, "VAT differs from both line and group rounding.");
            }
            total += (net ?? 0) + vat;
        }
        if ((decimal)fa.Element(N + "P_15")! != total)
            Error("GROSS", "Fa/P_15", "Invoice total must equal the taxable bases plus VAT.");
    }
}
