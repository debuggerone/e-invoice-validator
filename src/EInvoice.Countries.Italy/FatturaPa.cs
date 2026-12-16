// FPA12 and FPR12 share the invoice namespace but differ in recipient routing.
using System.Xml.Linq;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Italy;

public sealed record ItalianTransmission(string Sequence, string TaxRegime, string? TransmitterVatId = null, string? Pec = null);

public sealed class FatturaPa : NationalInvoice
{
    private static readonly XNamespace Ns = "http://ivaservizi.agenziaentrate.gov.it/docs/xsd/fatture/v1.2";
    private readonly NationalXml schema;
    private readonly ItalianTransmission? transmission;
    public override string Id { get; }

    public FatturaPa(string directory, ItalianTransmission? transmission = null, string version = "1.2.3")
    {
        this.transmission = transmission;
        Id = "IT-FatturaPA-" + version;
        schema = new NationalXml(directory, SchemaPins.dsig, version switch
        {
            "1.2.3" => SchemaPins.FPA3,
            "1.2.4" => SchemaPins.FPA4,
            _ => throw new ArgumentException("Unsupported FatturaPA schema.")
        });
    }

    private FatturaPa(FatturaPa source, ItalianTransmission transmission)
    {
        schema = source.schema;
        Id = source.Id;
        this.transmission = transmission;
    }

    public FatturaPa WithTransmission(ItalianTransmission options) => new(this, options);

    protected override void Check(XDocument xml)
    {
        Require(xml.Root?.Name == Ns + "FatturaElettronica", "IT-ROOT");
        schema.Validate(xml);
        var root = xml.Root!;
        var tx = root.Element("FatturaElettronicaHeader")!.Element("DatiTrasmissione")!;
        var profile = (string?)root.Attribute("versione");
        var code = tx.Element("CodiceDestinatario")!.Value;
        Require(profile is "FPA12" or "FPR12" && profile == (string?)tx.Element("FormatoTrasmissione"), "IT-PROFILE");
        Require(code.Length == (profile == "FPA12" ? 6 : 7) && (tx.Element("PECDestinatario") == null || code == "0000000"), "IT-ROUTING");
        foreach (var body in root.Elements("FatturaElettronicaBody"))
        {
            var goods = body.Element("DatiBeniServizi")!;
            var rows = goods.Elements("DettaglioLinee").ToArray();
            var vat = goods.Elements("DatiRiepilogo").ToArray();
            Require(rows.Select(x => (int)x.Element("NumeroLinea")!).Distinct().Count() == rows.Length, "IT-LINE-ID");
            foreach (var item in rows.Concat(vat))
                Require(((decimal)item.Element("AliquotaIVA")! == 0) == (item.Element("Natura") != null), "IT-NATURA");
            foreach (var row in rows)
            {
                Require(vat.Any(t => (decimal)t.Element("AliquotaIVA")! == (decimal)row.Element("AliquotaIVA")! &&
                    (string?)t.Element("Natura") == (string?)row.Element("Natura")), "IT-VAT-GROUP");
                if (!row.Elements("ScontoMaggiorazione").Any())
                    Require(Math.Abs(((decimal?)row.Element("Quantita") ?? 1) * (decimal)row.Element("PrezzoUnitario")! -
                        (decimal)row.Element("PrezzoTotale")!) <= 0.01m, "IT-LINE-NET");
            }
            var general = body.Element("DatiGenerali")!.Element("DatiGeneraliDocumento")!;
            if (!general.Elements("DatiCassaPrevidenziale").Any() && !general.Elements("ScontoMaggiorazione").Any()
                && vat.All(t => t.Element("SpeseAccessorie") == null && t.Element("Arrotondamento") == null))
            {
                foreach (var group in vat.GroupBy(t => ((decimal)t.Element("AliquotaIVA")!, (string?)t.Element("Natura"))))
                {
                    var basis = rows.Where(r => (decimal)r.Element("AliquotaIVA")! == group.Key.Item1 &&
                        (string?)r.Element("Natura") == group.Key.Item2).Sum(r => (decimal)r.Element("PrezzoTotale")!);
                    Require(Math.Abs(basis - group.Sum(t => (decimal)t.Element("ImponibileImporto")!)) <= 0.01m, "IT-BASE");
                }
            }
            foreach (var tax in vat)
                Require(Math.Abs(Math.Round((decimal)tax.Element("ImponibileImporto")! * (decimal)tax.Element("AliquotaIVA")! / 100,
                    2, MidpointRounding.AwayFromZero) - (decimal)tax.Element("Imposta")!) <= 0.01m, "IT-VAT");
        }
    }

    private static XElement VatId(string tag, string id)
    {
        Require(id.Length > 2, "Supply country-prefixed VAT ID.");
        return new(tag, new XElement("IdPaese", id[..2]), new XElement("IdCodice", id[2..]));
    }

    private static XElement Party(InvoiceParty p, string? regime = null)
    {
        return new XElement(regime == null ? "CessionarioCommittente" : "CedentePrestatore",
            new XElement("DatiAnagrafici", p.VatId == null ? null : VatId("IdFiscaleIVA", p.VatId),
                p.CompanyId == null ? null : new XElement("CodiceFiscale", p.CompanyId),
                new XElement("Anagrafica", new XElement("Denominazione", Required(p.Name))),
                regime == null ? null : new XElement("RegimeFiscale", regime)),
            new XElement("Sede", new XElement("Indirizzo", Required(p.Street)), new XElement("CAP", Required(p.PostalCode)),
                new XElement("Comune", Required(p.City)), p.Region == null ? null : new XElement("Provincia", p.Region),
                new XElement("Nazione", Required(p.CountryCode))));
    }

    private static XElement? Nature(InvoiceTaxSubtotal group) => group.Percent == 0
        ? new XElement("Natura", Required(group.ExemptionReasonCode)) : null;

    protected override XDocument Generate(InvoiceDocument model)
    {
        var tx = transmission ?? throw new InvalidDataException("Supply an Italian transmission sequence and tax regime.");
        var route = Required(model.Buyer!.EndpointId);
        var profile = route.Length == 6 ? "FPA12" : "FPR12";
        string type = model.TypeCode switch
        {
            "380" => "TD01", "381" => "TD04", "383" => "TD05", "386" => "TD02",
            _ => throw new InvalidDataException("Use native XML for this Italian document type.")
        };
        var header = new XElement("FatturaElettronicaHeader",
            new XElement("DatiTrasmissione", VatId("IdTrasmittente", Required(tx.TransmitterVatId ?? model.Seller!.VatId)),
                new XElement("ProgressivoInvio", tx.Sequence), new XElement("FormatoTrasmissione", profile),
                new XElement("CodiceDestinatario", route), tx.Pec == null ? null : new XElement("PECDestinatario", tx.Pec)),
            Party(model.Seller!, Required(tx.TaxRegime)), Party(model.Buyer));
        var general = new XElement("DatiGenerali", new XElement("DatiGeneraliDocumento",
            new XElement("TipoDocumento", type), new XElement("Divisa", Required(model.CurrencyCode)),
            new XElement("Data", model.IssueDate!.Value.ToString("yyyy-MM-dd", Inv)), new XElement("Numero", Required(model.Id)),
            new XElement("ImportoTotaleDocumento", Money(model.Totals!.TaxInclusiveAmount))),
            model.ReferencedInvoiceId == null ? null : new XElement("DatiFattureCollegate",
                new XElement("IdDocumento", model.ReferencedInvoiceId),
                model.ReferencedInvoiceDate is { } date ? new XElement("Data", date.ToString("yyyy-MM-dd", Inv)) : null));
        var goods = new XElement("DatiBeniServizi");
        foreach (var line in model.Lines)
        {
            var group = model.TaxSubtotals.Single(t => t.Percent == line.TaxPercent && t.CategoryCode == line.TaxCategoryCode);
            goods.Add(new XElement("DettaglioLinee", new XElement("NumeroLinea", Required(line.Id)),
                new XElement("Descrizione", Required(line.Description)),
                line.Quantity == null ? null : new XElement("Quantita", line.Quantity.Value.ToString("0.00######", Inv)),
                line.UnitCode == null ? null : new XElement("UnitaMisura", line.UnitCode),
                new XElement("PrezzoUnitario", line.UnitPrice?.ToString("0.00######", Inv)),
                new XElement("PrezzoTotale", line.NetAmount?.ToString("0.00######", Inv)),
                new XElement("AliquotaIVA", Money(line.TaxPercent)), Nature(group)));
        }
        foreach (var tax in model.TaxSubtotals)
            goods.Add(new XElement("DatiRiepilogo", new XElement("AliquotaIVA", Money(tax.Percent)), Nature(tax),
                new XElement("ImponibileImporto", Money(tax.TaxableAmount)), new XElement("Imposta", Money(tax.TaxAmount)),
                tax.ExemptionReason == null ? null : new XElement("RiferimentoNormativo", tax.ExemptionReason)));
        var body = new XElement("FatturaElettronicaBody", general, goods);
        if (model.Payment is { } payment)
        {
            var method = payment.MeansCode switch { "30" => "MP05", "10" => "MP01", "48" => "MP08",
                _ => throw new InvalidDataException("Unsupported payment method.") };
            body.Add(new XElement("DatiPagamento", new XElement("CondizioniPagamento", "TP02"),
                new XElement("DettaglioPagamento", new XElement("ModalitaPagamento", method),
                    model.DueDate is { } due ? new XElement("DataScadenzaPagamento", due.ToString("yyyy-MM-dd", Inv)) : null,
                    new XElement("ImportoPagamento", Money(model.Totals.PayableAmount)),
                    payment.AccountId == null ? null : new XElement("IBAN", payment.AccountId))));
        }
        return new XDocument(new XElement(Ns + "FatturaElettronica", new XAttribute(XNamespace.Xmlns + "p", Ns.NamespaceName),
            new XAttribute("versione", profile), header, body));
    }

    protected override InvoiceDocument Project(XElement root, Fields f)
    {
        Require(root.Elements("FatturaElettronicaBody").Count() == 1, "Use ReadNative for invoice batches.");
        var header = root.Element("FatturaElettronicaHeader")!;
        var tx = header.Element("DatiTrasmissione")!;
        f.Mark(root.Attribute("versione"));
        f.Mark(tx.Element("FormatoTrasmissione"));
        InvoiceParty ReadParty(string name, bool buyer)
        {
            var p = header.Element(name)!;
            var id = p.Element("DatiAnagrafici")!;
            var vat = id.Element("IdFiscaleIVA");
            var address = p.Element("Sede");
            return new InvoiceParty(f.Get(id.Element("Anagrafica"), "Denominazione"),
                EndpointId: buyer ? f.Get(tx, "CodiceDestinatario") : null,
                VatId: vat == null ? null : f.Get(vat, "IdPaese") + f.Get(vat, "IdCodice"),
                CompanyId: f.Get(id, "CodiceFiscale"), CountryCode: f.Get(address, "Nazione"),
                Street: f.Get(address, "Indirizzo"), PostalCode: f.Get(address, "CAP"),
                City: f.Get(address, "Comune"), Region: f.Get(address, "Provincia"));
        }
        var body = root.Element("FatturaElettronicaBody")!;
        var general = body.Element("DatiGenerali")!;
        var doc = general.Element("DatiGeneraliDocumento")!;
        var reference = general.Element("DatiFattureCollegate");
        var goods = body.Element("DatiBeniServizi")!;
        var type = f.Get(doc, "TipoDocumento") switch
        {
            "TD01" => "380", "TD04" => "381", "TD05" => "383", "TD02" => "386",
            _ => throw new InvalidDataException("Use native XML for this Italian document type.")
        };
        static string Category(XElement node) => ((string?)node.Element("Natura")) switch
        {
            null => "S", "N4" => "E", "N3.1" => "G", "N3.2" => "K",
            string n when n.StartsWith("N6.", StringComparison.Ordinal) => "AE", _ => "O"
        };
        var lines = goods.Elements("DettaglioLinee").Select(l => new InvoiceLine(f.Get(l,"NumeroLinea"),
            f.Get(l,"Descrizione"), f.Number(l,"Quantita"), f.Get(l,"UnitaMisura"), f.Number(l,"PrezzoUnitario"),
            f.Number(l,"PrezzoTotale"), Category(l), f.Number(l,"AliquotaIVA"), "VAT")).ToArray();
        var taxes = goods.Elements("DatiRiepilogo").Select(t => new InvoiceTaxSubtotal(Category(t), f.Number(t,"AliquotaIVA"),
            f.Number(t,"ImponibileImporto"), f.Number(t,"Imposta"), "VAT", f.Get(t,"Natura"), f.Get(t,"RiferimentoNormativo"))).ToArray();
        var net = taxes.Sum(t => t.TaxableAmount);
        var vatTotal = taxes.Sum(t => t.TaxAmount);
        var total = f.Number(doc,"ImportoTotaleDocumento") ?? net + vatTotal;
        var payment = body.Element("DatiPagamento")?.Element("DettaglioPagamento");
        var method = ((string?)payment?.Element("ModalitaPagamento")) switch { "MP05" => "30", "MP01" => "10", "MP08" => "48", _ => null };
        if (method != null) f.Mark(payment!.Element("ModalitaPagamento"));
        return new InvoiceDocument
        {
            Syntax = type == "381" ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice, TypeCode = type,
            Id = f.Get(doc, "Numero"), IssueDate = f.Date(doc, "Data"), CurrencyCode = f.Get(doc, "Divisa"),
            Seller = ReadParty("CedentePrestatore", false), Buyer = ReadParty("CessionarioCommittente", true),
            ReferencedInvoiceId = f.Get(reference,"IdDocumento"), ReferencedInvoiceDate = f.Date(reference,"Data"),
            Lines = lines, TaxSubtotals = taxes, DueDate = f.Date(payment,"DataScadenzaPagamento"),
            Payment = payment == null ? null : new InvoicePayment(method, f.Get(payment,"IBAN"), null),
            Totals = new(lines.Sum(l => l.NetAmount), net, vatTotal, total, null, null, null, null, f.Number(payment,"ImportoPagamento") ?? total)
        };
    }
}
