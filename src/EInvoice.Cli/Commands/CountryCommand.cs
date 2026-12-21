// Resolve discoverable routes from the same registry used for execution.
using System.Text.Json;

internal static class CountryCommand
{
    private static readonly Dictionary<string, string> National = new()
    {
        ["italy"] = "IT", ["hungary"] = "HU", ["romania"] = "RO", ["spain"] = "ES",
        ["switzerland"] = "CH", ["austria"] = "AT"
    };

    internal static bool IsNational(string name) => National.ContainsKey(name) || NationalOptions.IsRegional(name);

    private sealed record Route(string Code, string Country, string Command);

    private static IEnumerable<Route> Routes()
    {
        foreach (var name in NationalOptions.RegionNames)
            yield return new(NationalOptions.Region(name)!.Country, name, $"{name} <peppol-package> validate <invoice.xml>");
        foreach (var (name, code) in National)
            yield return new(code, name, name == "switzerland" ? "switzerland - validate <input>" :
                $"{name} <schema-directory> validate <invoice.xml>");
        yield return new("NL", "netherlands", "validate <nlcius-package> <version> <invoice.xml>");
        yield return new("DK", "denmark", "oioubl <oioubl-package> from-json <input> <output> --sellerHouse=12 --buyerHouse=7");
        yield return new("PL", "poland", "poland <schema-directory> validate <invoice.xml>");
        yield return new("FR", "france", "france-1.5-invoice <package> <invoice.xml> --other-processing --manifest-sha256=<hash>");
        yield return new("FR", "france", "france-1.5-cdar <package> <message.xml> --public-platform --manifest-sha256=<hash>");
        yield return new("DE", "germany", "validate <xrechnung-or-zugferd-package> <version> <invoice.xml>");
        foreach (var (code, name) in new[] { ("JP","japan"), ("AU","australia"), ("NZ","new-zealand"),
            ("SG","singapore"), ("MY","malaysia"), ("AE","united-arab-emirates"), ("OM","oman") })
            yield return new(code, name, "validate <pint-package> <version> <invoice.xml>");
    }

    internal static int Run(string[] args)
    {
        var json = args[^1] == "--json";
        var length = args.Length - (json ? 1 : 0);
        if (length > 2 || length == 2 && args[1].StartsWith('-')) return CliOutput.Usage();
        var query = length == 2 ? args[1].Replace(' ', '-') : "";
        var rows = Routes().Where(r => query.Length == 2
                ? r.Code.Equals(query, StringComparison.OrdinalIgnoreCase)
                : r.Country.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Country, StringComparer.Ordinal).ToArray();
        if (json) Console.WriteLine(JsonSerializer.Serialize(rows, JsonSerializerOptions.Web));
        else foreach (var row in rows) Console.WriteLine($"{row.Code}  {row.Country,-24} einvoice {row.Command}");
        if (rows.Length > 0) return 0;
        Console.Error.WriteLine("No matching country. Run einvoice countries to list all routes.");
        return 64;
    }
}
