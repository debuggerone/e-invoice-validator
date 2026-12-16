// Shared CLI and HTTP operations. Network access always requires explicit operator configuration.
using System.Text.Json;
using EInvoice.Countries.Poland;
using EInvoice.Validation;

namespace EInvoice.KSeF;

public static class PolandOperations
{
    public static Fa3Conversion Convert(Fa3 fa, string target, byte[] input, Fa3Options options) => target switch
    {
        "from-json" => fa.Import(input, true, options),
        "from-xml" => fa.Import(input, false, options),
        "json" => fa.Export(input, InvoiceSyntax.UblInvoice, true, options.AllowLossy),
        "ubl" => fa.Export(input, InvoiceSyntax.UblInvoice, false, options.AllowLossy),
        "credit-note" => fa.Export(input, InvoiceSyntax.UblCreditNote, false, options.AllowLossy),
        "cii" => fa.Export(input, InvoiceSyntax.CrossIndustryInvoice, false, options.AllowLossy),
        _ => throw new ArgumentException("Unknown FA(3) operation.")
    };

    public static async Task<byte[]> ExchangeAsync(Fa3 schema, string operation, string[] ids,
        byte[]? xml, CancellationToken ct)
    {
        var environment = Environment.GetEnvironmentVariable("EINVOICE_KSEF_ENVIRONMENT") switch
        {
            "test" => KsefEnvironment.Test, "demo" => KsefEnvironment.Demo, "production" => KsefEnvironment.Production,
            _ => throw new InvalidOperationException("Set EINVOICE_KSEF_ENVIRONMENT explicitly.")
        };
        var file = Environment.GetEnvironmentVariable("EINVOICE_KSEF_TOKEN_FILE");
        var nip = Environment.GetEnvironmentVariable("EINVOICE_KSEF_NIP");
        if (file == null || !Path.IsPathFullyQualified(file) || !Fa3.IsNip(nip))
            throw new InvalidOperationException("Configure the KSeF NIP and token file.");
        using var client = new KsefClient(schema, environment);
        var access = await client.AuthenticateAsync(nip!, (await File.ReadAllTextAsync(file, ct)).Trim(), ct);
        return (operation, ids.Length) switch
        {
            ("send", 0) when xml != null => JsonSerializer.SerializeToUtf8Bytes(await client.SubmitAsync(access, xml, ct)),
            ("status", 1) => JsonSerializer.SerializeToUtf8Bytes(await client.StatusAsync(access, ids[0], null, ct)),
            ("status", 2) => JsonSerializer.SerializeToUtf8Bytes(await client.StatusAsync(access, ids[0], ids[1], ct)),
            ("list", 1) => JsonSerializer.SerializeToUtf8Bytes(await client.SessionInvoicesAsync(access, ids[0], ct)),
            ("upo", 2) => await client.UpoAsync(access, ids[0], ids[1], ct),
            ("download", 1) => await client.DownloadAsync(access, ids[0], ct),
            ("inbox", 2 or 3) => JsonSerializer.SerializeToUtf8Bytes(await client.InboxAsync(access,
                DateTimeOffset.Parse(ids[0], System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(ids[1], System.Globalization.CultureInfo.InvariantCulture),
                ids.Length == 3 ? int.Parse(ids[2], System.Globalization.CultureInfo.InvariantCulture) : 0, ct)),
            _ => throw new ArgumentException("Invalid KSeF operation or argument count.")
        };
    }
}
