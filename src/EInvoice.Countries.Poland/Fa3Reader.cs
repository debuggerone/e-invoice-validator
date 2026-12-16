// Project a native FA(3) document into the shared model while accounting for every unconsumed field.
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Poland;

public sealed partial class Fa3
{
    public InvoiceReadResult ToModel(byte[] xml, InvoiceSyntax syntax = InvoiceSyntax.UblInvoice)
    {
        if (syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice))
            throw new ArgumentOutOfRangeException(nameof(syntax));
        var findings = Validate(xml);
        if (findings.Count > 0) throw new InvalidDataException(findings[0].Message);
        var root = Read(xml).Root!;
        var fa = root.Element(N + "Fa")!;
        var used = new HashSet<XElement>();
        var losses = new List<string>();
        string? Get(XElement? parent, string key)
        {
            if (parent?.Element(N + key) is not { } element) return null;
            used.Add(element);
            return element.Value;
        }
        decimal? Amount(XElement parent, string key) => Get(parent, key) is { } value ? Number(value) : null;
        DateOnly? Date(XElement? parent, string key) => Get(parent, key) is { } date
            ? DateOnly.ParseExact(date, "yyyy-MM-dd", Inv) : null;
        void Default(XElement? parent, string key, string expected)
        {
            if (parent?.Element(N + key) is { } field && field.Value == expected) used.Add(field);
        }
        InvoiceParty Party(string node)
        {
            var party = root.Element(N + node)!;
            var id = party.Element(N + "DaneIdentyfikacyjne");
            var address = party.Element(N + "Adres");
            var contact = party.Element(N + "DaneKontaktowe");
            Default(party, "JST", "2");
            Default(party, "GV", "2");
            Default(id, "BrakID", "1");
            var vat = Get(id, "NIP") is { } nip ? "PL" + nip :
                Get(id, "NrVatUE") is { } eu ? Get(id, "KodUE") + eu : null;
            return new InvoiceParty(Get(id, "Nazwa"), VatId: vat, CountryCode: Get(address, "KodKraju"),
                Street: Get(address, "AdresL1"), AdditionalStreet: Get(address, "AdresL2"),
                ContactEmail: Get(contact, "Email"), ContactTelephone: Get(contact, "Telefon"));
        }
        var header = root.Element(N + "Naglowek");
        foreach (var key in new[] { "KodFormularza", "WariantFormularza", "DataWytworzeniaFa" }) Get(header, key);
        var flags = fa.Element(N + "Adnotacje");
        foreach (var key in new[] { "P_16", "P_17", "P_18", "P_18A", "P_23" }) Default(flags, key, "2");
        Default(flags?.Element(N + "NoweSrodkiTransportu"), "P_22N", "1");
        Default(flags?.Element(N + "PMarzy"), "P_PMarzyN", "1");
        var exemption = flags?.Element(N + "Zwolnienie");
        Default(exemption, "P_19N", "1");
        var kind = Get(fa, "RodzajFaktury");
        var type = kind switch { "VAT" => "380", "KOR" => "384", "ZAL" => "386", _ => null };
        if (type is null) losses.Add("/Faktura/Fa/RodzajFaktury (" + kind + ")");
        if (syntax == InvoiceSyntax.UblCreditNote)
        {
            if (kind != "KOR") throw new InvalidDataException("A VAT invoice cannot be recast as a credit note.");
            losses.Add("/Faktura/Fa/RodzajFaktury (correction amounts require credit-note sign review)");
            type = "381";
        }
        var lines = fa.Elements(N + "FaWiersz").Select(row =>
        {
            var code = Get(row, "P_12");
            var rate = Rates.FirstOrDefault(x => x.Rate == code);
            if (rate.Key == null || code == "np II") losses.Add("/Faktura/Fa/FaWiersz/P_12 (" + code + ")");
            var quantity = Amount(row, "P_8B");
            if (code == "np II") losses.Add("/Faktura/Fa/FaWiersz/P_12 (np II)");
            var discount = Amount(row, "P_10");
            if (discount != null && quantity is null or 0)
                losses.Add("/Faktura/Fa/FaWiersz/P_10 (unit discount without a nonzero quantity)");
            discount *= quantity;
            var gtin = Get(row, "GTIN");
            return new InvoiceLine(Get(row, "NrWierszaFa"), Get(row, "P_7"), quantity,
                Get(row, "P_8A"), Amount(row, "P_9A"), Amount(row, "P_11"), rate.Category, rate.Percent, "VAT",
                discount == null ? null : [new InvoiceAdjustment(false, discount, null, null, null, null, null, null, null)],
                SellerItemId: Get(row, "Indeks"), StandardItemId: gtin, StandardItemScheme: gtin == null ? null : "0160");
        }).ToArray();
        var taxes = new List<InvoiceTaxSubtotal>();
        foreach (var group in Rates.GroupBy(r => r.Key))
        {
            if (Amount(fa, "P_13_" + group.Key) is not { } basis) continue;
            var matches = group.Where(r => lines.Any(l => l.TaxCategoryCode == r.Category && l.TaxPercent == r.Percent)).ToArray();
            var rate = matches.Length == 1 ? matches[0] : group.First();
            if (matches.Length != 1 && group.Count() > 1)
                losses.Add("/Faktura/Fa/P_13_" + group.Key + " (ambiguous VAT rate)");
            string? reason = null;
            if (rate.Category == "E")
            {
                Default(exemption, "P_19", "1");
                reason = Get(exemption, "P_19A") ?? Get(exemption, "P_19B") ?? Get(exemption, "P_19C");
                if (exemption?.Element(N + "P_19C") == null) losses.Add("/Faktura/Fa/Adnotacje/Zwolnienie (legal basis type)");
            }
            taxes.Add(new(rate.Category, rate.Percent, basis, Amount(fa, "P_14_" + group.Key) ?? 0, "VAT", ExemptionReason: reason));
        }
        var payment = fa.Element(N + "Platnosc");
        var means = (string?)payment?.Element(N + "FormaPlatnosci");
        var mappedMeans = means switch { "6" => "30", "1" => "10", "2" => "48", _ => null };
        if (mappedMeans != null) Get(payment, "FormaPlatnosci");
        var account = payment?.Element(N + "RachunekBankowy");
        var refs = fa.Elements(N + "DaneFaKorygowanej").Select(r =>
            new InvoiceReference(Get(r, "NrFaKorygowanej"), Date(r, "DataWystFaKorygowanej"))).ToArray();
        var total = Amount(fa, "P_15");
        var period = fa.Element(N + "OkresFa");
        var model = new InvoiceDocument
        {
            Syntax = syntax, Id = Get(fa, "P_2"), IssueDate = Date(fa, "P_1"), TypeCode = type,
            Seller = Party("Podmiot1"), Buyer = Party("Podmiot2"), CurrencyCode = Get(fa, "KodWaluty"),
            DeliveryDate = Date(fa, "P_6"), PeriodStart = Date(period, "P_6_Od"), PeriodEnd = Date(period, "P_6_Do"),
            DueDate = Date(payment?.Element(N + "TerminPlatnosci"), "Termin"),
            Payment = mappedMeans == null && account == null ? null :
                new InvoicePayment(mappedMeans, Get(account, "NrRB"), Get(account, "SWIFT")),
            ReferencedInvoiceId = refs.FirstOrDefault()?.Id, ReferencedInvoiceDate = refs.FirstOrDefault()?.IssueDate,
            AdditionalInvoiceReferences = refs.Skip(1).ToArray(), Lines = lines, TaxSubtotals = taxes,
            Totals = new(lines.Sum(x => x.NetAmount), taxes.Sum(x => x.TaxableAmount), taxes.Sum(x => x.TaxAmount),
                total, null, null, null, null, AmountOrDefault())
        };
        decimal? AmountOrDefault() => fa.Element(N + "Rozliczenie") is { } settlement
            ? Amount(settlement, "DoZaplaty") ?? total : payment?.Element(N + "Zaplacono")?.Value == "1" ? 0 : total;
        foreach (var element in root.DescendantsAndSelf())
        {
            string Path() => "/" + string.Join("/", element.AncestorsAndSelf().Reverse().Select(e => e.Name.LocalName));
            if (!element.HasElements && !used.Contains(element)) losses.Add(Path());
            foreach (var a in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
                if (element.Name != N + "KodFormularza" || a.Name.LocalName is not ("kodSystemowy" or "wersjaSchemy"))
                    losses.Add(Path() + "/@" + a.Name.LocalName);
        }
        return new(model, losses.Distinct().ToArray(), []);
    }
}
