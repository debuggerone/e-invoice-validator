// Generate Ministry documents in XSD order and check both sides of each conversion.
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Poland;

public sealed record Fa3Conversion(byte[]? Content, IReadOnlyList<string> Losses)
{
    public bool Succeeded => Content != null;
}

public sealed record Fa3Options(bool AllowLossy = false, bool OriginalOutsideKsef = false,
    string? OriginalKsefNumber = null, DateTimeOffset? Created = null);

public sealed partial class Fa3
{
    private static XElement E(string key, params object?[] children) => new(N + key, children);
    private static XElement? Field(string name, object? value) => value == null ? null :
        E(name, value switch
        {
            DateOnly date => date.ToString("yyyy-MM-dd", Inv),
            decimal amount => amount.ToString("0.############################", Inv),
            _ => value
        });

    private static XElement Party(InvoiceParty party, bool seller)
    {
        var vat = party.VatId ?? party.CompanyId;
        object identity;
        if (vat?.StartsWith("PL", StringComparison.Ordinal) == true) identity = E("NIP", vat[2..]);
        else if (IsNip(vat)) identity = E("NIP", vat);
        else if (!seller && vat is { Length: > 2 } && vat[..2].All(char.IsAsciiLetterUpper))
            identity = new[] { E("KodUE", vat[..2]), E("NrVatUE", vat[2..]) };
        else if (!seller && vat == null) identity = E("BrakID", 1);
        else throw new InvalidDataException("A valid tax identifier is required.");
        var address2 = string.Join(" ", new[] { party.AdditionalStreet, party.PostalCode, party.City }
            .Where(s => !string.IsNullOrEmpty(s)));
        return E(seller ? "Podmiot1" : "Podmiot2", E("DaneIdentyfikacyjne", identity, Field("Nazwa", party.Name)),
            party.Street == null ? null : E("Adres", Field("KodKraju", party.CountryCode), E("AdresL1", party.Street),
                address2.Length == 0 ? null : E("AdresL2", address2)),
            party.ContactEmail == null && party.ContactTelephone == null ? null :
                E("DaneKontaktowe", Field("Email", party.ContactEmail), Field("Telefon", party.ContactTelephone)),
            seller ? null : E("JST", 2), seller ? null : E("GV", 2));
    }

    private static (string Key, string Rate) Tax(string? category, decimal? percent)
    {
        foreach (var r in Rates)
            if (r.Category == category && r.Percent == percent) return (r.Key, r.Rate);
        throw new InvalidDataException("Unsupported Polish VAT category or rate.");
    }

    private static XElement Line(InvoiceLine line, int index)
    {
        var discount = line.Adjustments?.Where(a => a.IsCharge == false).Sum(a => a.Amount);
        // The shared model stores a line allowance. FA(3) example 4 uses a per-unit discount.
        if (discount is not null and not 0)
        {
            if (line.Quantity is null or 0) throw new InvalidDataException("A unit discount requires a nonzero quantity.");
            discount /= line.Quantity;
        }
        var number = int.TryParse(line.Id, out var n) && n > 0 ? n : index + 1;
        return E("FaWiersz", E("NrWierszaFa", number), Field("P_7", line.Description), Field("Indeks", line.SellerItemId),
            Field("GTIN", line.StandardItemScheme == "0160" ? line.StandardItemId : null),
            Field("P_8A", line.UnitCode), Field("P_8B", line.Quantity), Field("P_9A", line.UnitPrice),
            discount == 0 ? null : Field("P_10", discount), Field("P_11", line.NetAmount),
            E("P_12", Tax(line.TaxCategoryCode, line.TaxPercent).Rate));
    }

    public Fa3Conversion FromModel(InvoiceDocument model, Fa3Options? options = null)
    {
        options ??= new();
        if (model.Seller == null || model.Buyer == null || model.Totals?.TaxInclusiveAmount == null ||
            model.Lines.Count == 0 || model.TaxSubtotals.Count == 0)
            throw new InvalidDataException("Parties, lines, VAT breakdowns and totals are required.");
        var kind = model.TypeCode switch
        {
            "380" => "VAT", "384" or "381" => "KOR",
            _ => throw new InvalidDataException("Use native FA(3) XML for this invoice type.")
        };
        if (kind == "KOR" && (model.ReferencedInvoiceId == null || model.ReferencedInvoiceDate == null ||
            options.OriginalOutsideKsef == (options.OriginalKsefNumber != null)))
            throw new InvalidDataException("Specify the original invoice date, ID and either its KSeF number or explicit outside-KSeF origin.");
        var fa = E("Fa", Field("KodWaluty", model.CurrencyCode), Field("P_1", model.IssueDate), Field("P_2", model.Id),
            Field("P_6", model.DeliveryDate), model.PeriodStart == null ? null :
                E("OkresFa", Field("P_6_Od", model.PeriodStart), Field("P_6_Do", model.PeriodEnd)));
        var groups = model.TaxSubtotals.GroupBy(x => Tax(x.CategoryCode, x.Percent).Key).ToDictionary(g => g.Key);
        foreach (var key in Rates.Select(x => x.Key).Distinct())
        {
            if (!groups.TryGetValue(key, out var group)) continue;
            fa.Add(Field("P_13_" + key, group.Sum(x => x.TaxableAmount)));
            if (key is "1" or "2" or "3" or "4") fa.Add(Field("P_14_" + key, group.Sum(x => x.TaxAmount)));
        }
        var exempt = model.TaxSubtotals.FirstOrDefault(x => x.CategoryCode == "E");
        fa.Add(Field("P_15", model.Totals.TaxInclusiveAmount),
            E("Adnotacje", E("P_16", 2), E("P_17", 2), E("P_18", groups.ContainsKey("10") ? 1 : 2), E("P_18A", 2),
                exempt == null ? E("Zwolnienie", E("P_19N", 1)) :
                    E("Zwolnienie", E("P_19", 1), Field("P_19C", exempt.ExemptionReason)),
                E("NoweSrodkiTransportu", E("P_22N", 1)), E("P_23", 2), E("PMarzy", E("P_PMarzyN", 1))),
            E("RodzajFaktury", kind));
        if (kind == "KOR")
            fa.Add(E("DaneFaKorygowanej", Field("DataWystFaKorygowanej", model.ReferencedInvoiceDate),
                Field("NrFaKorygowanej", model.ReferencedInvoiceId), options.OriginalOutsideKsef ? E("NrKSeFN", 1) : E("NrKSeF", 1),
                Field("NrKSeFFaKorygowanej", options.OriginalKsefNumber)));
        fa.Add(model.Lines.Select(Line));
        if (model.DueDate != null || model.Payment != null)
            fa.Add(E("Platnosc", model.DueDate == null ? null : E("TerminPlatnosci", Field("Termin", model.DueDate)),
                Field("FormaPlatnosci", model.Payment?.MeansCode switch { "30" => "6", "10" => "1", "48" => "2", _ => null }),
                model.Payment?.AccountId is not { } account ? null : E("RachunekBankowy", E("NrRB", account),
                    Field("SWIFT", model.Payment.FinancialInstitutionId))));
        var root = E("Faktura", E("Naglowek",
            E("KodFormularza", new XAttribute("kodSystemowy", "FA (3)"), new XAttribute("wersjaSchemy", "1-0E"), "FA"),
            E("WariantFormularza", 3), E("DataWytworzeniaFa", (options.Created ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv))),
            Party(model.Seller, true), Party(model.Buyer, false), fa);
        var bytes = Write(new XDocument(root));
        var replay = ToModel(bytes);
        var losses = InvoiceConverter.CompareModel(model, replay.Document!);
        if (model.TypeCode == "381") losses.Add("/model/TypeCode (review signed correction amounts)");
        return Result(bytes, losses, options.AllowLossy);
    }

    private static Fa3Conversion Result(byte[] bytes, IEnumerable<string> paths, bool allowLossy)
    {
        var losses = paths.Distinct().ToArray();
        return new(losses.Length == 0 || allowLossy ? bytes : null, losses);
    }

    public Fa3Conversion Import(byte[] input, bool json, Fa3Options? options = null)
    {
        options ??= new();
        if (json)
        {
            var value = InvoiceJson.Read(input);
            if (!value.Calculate) return FromModel(value.Document, options);
            input = InvoiceJson.PrepareXml(value);
        }
        var source = InvoiceXml.Read(input);
        if (!source.Succeeded) throw new InvalidDataException("Invalid source invoice.");
        var projected = FromModel(source.Document!, options with { AllowLossy = true });
        return Result(projected.Content!, source.UnsupportedPaths.Concat(projected.Losses), options.AllowLossy);
    }

    public Fa3Conversion Export(byte[] input, InvoiceSyntax syntax, bool json, bool allowLossy = false)
    {
        var source = ToModel(input, syntax);
        var model = source.Document!;
        if (source.UnsupportedPaths.Count > 0 && (!allowLossy || model.TypeCode == null))
            return new(null, source.UnsupportedPaths);
        if (json) return Result(InvoiceJson.Write(new("1", model)), source.UnsupportedPaths, allowLossy);
        var output = InvoiceXml.Write(model);
        var replay = InvoiceXml.Read(output);
        if (!replay.Succeeded) throw new InvalidDataException("Cannot reconstruct target invoice.");
        return Result(output, source.UnsupportedPaths.Concat(replay.UnsupportedPaths)
            .Concat(InvoiceConverter.CompareModel(model, replay.Document!)), allowLossy);
    }
}
