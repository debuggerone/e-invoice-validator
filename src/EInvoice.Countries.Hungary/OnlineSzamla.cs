// Native NAV 3.0 data reports and the normal-invoice projection used by ERP clients.
using System.Xml.Linq;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Hungary;

public sealed record NavReportOptions(string Appearance, decimal ExchangeRate = 1, int? ModificationIndex = null,
    bool WithoutMaster = false);

public sealed class OnlineSzamla : NationalInvoice
{
    public const string Namespace = "http://schemas.nav.gov.hu/OSA/3.0/data";
    private static readonly XNamespace D = Namespace;
    private static readonly XNamespace B = "http://schemas.nav.gov.hu/OSA/3.0/base";
    private readonly NationalXml schema;
    private readonly NavReportOptions? options;

    public OnlineSzamla(string directory, NavReportOptions? options = null)
        : this(new NationalXml(directory, SchemaPins.common, SchemaPins.invoiceBase, SchemaPins.invoiceData), options) { }

    private OnlineSzamla(NationalXml schema, NavReportOptions? options)
    {
        this.schema = schema;
        this.options = options;
    }

    public OnlineSzamla WithOptions(NavReportOptions options) => new(schema, options);
    public override string Id => "HU-OSA-3.0";
    private static readonly Dictionary<string,string> Units = new()
    {
        ["C62"]="PIECE", ["KGM"]="KILOGRAM", ["HUR"]="HOUR", ["MTR"]="METER", ["LTR"]="LITER",
        ["KWH"]="KWH", ["DAY"]="DAY", ["MIN"]="MINUTE", ["KMT"]="KILOMETER", ["TNE"]="TON"
    };

    protected override void Check(XDocument xml)
    {
        Require(xml.Root?.Name == D + "InvoiceData", "HU-ROOT");
        schema.Validate(xml);
        foreach (var invoice in xml.Descendants(D + "invoice"))
        {
            var head = invoice.Element(D + "invoiceHead")!;
            var buyer = head.Element(D + "customerInfo");
            var status = (string?)buyer?.Element(D + "customerVatStatus");
            if (status == "PRIVATE_PERSON")
                Require(!buyer!.Elements().Any(e => e.Name != D + "customerVatStatus"), "HU-PRIVATE");
            if (status == "DOMESTIC")
                Require(buyer!.Element(D + "customerVatData")?.Element(D + "customerTaxNumber") != null, "HU-CUSTOMER-TAX");
            var detail = head.Element(D + "invoiceDetail")!;
            var rate = (decimal)detail.Element(D + "exchangeRate")!;
            Require(rate > 0 && ((string?)detail.Element(D + "currencyCode") != "HUF" || rate == 1), "HU-EXCHANGE");
            var rows = invoice.Element(D + "invoiceLines")?.Elements(D + "line").ToArray() ?? [];
            Require(rows.Select(r => (int)r.Element(D + "lineNumber")!).Distinct().Count() == rows.Length, "HU-LINE-ID");
            var summary = invoice.Element(D + "invoiceSummary")!;
            if (summary.Element(D + "summaryNormal") is not { } normal) continue;
            foreach (var suffix in new[] { "", "HUF" })
            {
                decimal Sum(string group, string field) => normal.Elements(D + "summaryByVatRate")
                    .Sum(t => (decimal?)t.Element(D + group)?.Element(D + (field + suffix)) ?? 0);
                var net = (decimal)normal.Element(D + ("invoiceNetAmount" + suffix))!;
                var vat = (decimal)normal.Element(D + ("invoiceVatAmount" + suffix))!;
                Require(net == Sum("vatRateNetData", "vatRateNetAmount"), "HU-BASE");
                Require(vat == Sum("vatRateVatData", "vatRateVatAmount"), "HU-VAT");
                if (summary.Element(D + "summaryGrossData")?.Element(D + ("invoiceGrossAmount" + suffix)) is { } gross)
                    Require(Math.Abs((decimal)gross - net - vat) <= 0.01m, "HU-GROSS");
            }
            if (rows.Length > 0 && rows.All(r => r.Element(D + "lineAmountsNormal") != null))
            {
                decimal RowSum(string name, string field) => rows.Sum(r =>
                    (decimal?)r.Element(D + "lineAmountsNormal")!.Element(D + name)?.Element(D + field) ?? 0);
                Require(RowSum("lineNetAmountData","lineNetAmount") == (decimal)normal.Element(D + "invoiceNetAmount")!, "HU-LINE-NET");
                // NAV permits omission of lineVatData. Missing VAT is not a declaration of zero.
                if (rows.All(row => row.Element(D + "lineAmountsNormal")!.Element(D + "lineVatData") != null))
                    Require(RowSum("lineVatData","lineVatAmount") == (decimal)normal.Element(D + "invoiceVatAmount")!, "HU-LINE-VAT");
            }
        }
    }

    private static XElement E(string name, params object?[] children) => new(D + name, children);
    private static XElement Party(InvoiceParty p, bool supplier)
    {
        var prefix = supplier ? "supplier" : "customer";
        var id = Required(p.VatId);
        Require(id.StartsWith("HU", StringComparison.Ordinal) && id.Length is 10 or 13, "Supply HU plus 8 or 11 digits.");
        var tax = E(prefix + "TaxNumber", new XElement(B + "taxpayerId",id[2..10]),
            id.Length == 13 ? new XElement(B + "vatCode",id[10..11]) : null,
            id.Length == 13 ? new XElement(B + "countyCode",id[11..]) : null);
        return E(prefix + "Info", supplier ? null : E("customerVatStatus","DOMESTIC"),
            supplier ? tax : E("customerVatData",tax), E(prefix + "Name", Required(p.Name)),
            E(prefix + "Address", new XElement(B + "simpleAddress",
                new XElement(B + "countryCode",Required(p.CountryCode)),
                p.Region == null ? null : new XElement(B + "region",p.Region),
                new XElement(B + "postalCode",Required(p.PostalCode)), new XElement(B + "city",Required(p.City)),
                new XElement(B + "additionalAddressDetail",Required(p.Street)))));
    }

    protected override XDocument Generate(InvoiceDocument model)
    {
        var report = options ?? throw new InvalidDataException("Specify the appearance of the original invoice.");
        Require(model.TypeCode is "380" or "384", "Use native XML for this NAV invoice type.");
        var correction = model.TypeCode == "384";
        Require(correction == (report.ModificationIndex != null), "Supply a modification index only for corrections.");
        Require(model.DeliveryDate != null, "Supply the tax delivery date.");
        var exchange = report.ExchangeRate;
        Require(model.CurrencyCode == "HUF" || exchange != 1, "Supply a foreign-currency exchange rate.");
        decimal Huf(decimal n) => Math.Round(n * exchange, 2, MidpointRounding.AwayFromZero);
        XElement[] Pair(string name, decimal amount) => [E(name,amount), E(name + "HUF",Huf(amount))];
        var detail = E("invoiceDetail", E("invoiceCategory","NORMAL"),
            E("invoiceDeliveryDate",model.DeliveryDate!.Value.ToString("yyyy-MM-dd",Inv)),
            E("currencyCode",Required(model.CurrencyCode)), E("exchangeRate",exchange),
            model.DueDate is { } due ? E("paymentDate",due.ToString("yyyy-MM-dd",Inv)) : null,
            E("invoiceAppearance",report.Appearance));
        var lines = E("invoiceLines", E("mergedItemIndicator",false));
        var normal = E("summaryNormal");
        foreach (var line in model.Lines)
        {
            Require(line.TaxCategoryCode is "S" or "Z" && line.TaxPercent != null && line.NetAmount != null &&
                line.Quantity != null && line.UnitPrice != null, "A priced VAT line is required.");
            var unit = Units.GetValueOrDefault(Required(line.UnitCode), "OWN");
            var net = line.NetAmount!.Value;
            var percent = line.TaxPercent!.Value / 100;
            var tax = Math.Round(net * percent, 2, MidpointRounding.AwayFromZero);
            lines.Add(E("line", E("lineNumber",Required(line.Id)),
                correction ? E("lineModificationReference", E("lineNumberReference",line.Id), E("lineOperation","MODIFY")) : null,
                E("lineExpressionIndicator",true), E("lineDescription",Required(line.Description)), E("quantity",line.Quantity),
                E("unitOfMeasure",unit), unit == "OWN" ? E("unitOfMeasureOwn",line.UnitCode) : null,
                E("unitPrice",line.UnitPrice), E("unitPriceHUF", Math.Round(line.UnitPrice!.Value * exchange, 6)),
                E("lineAmountsNormal", E("lineNetAmountData",Pair("lineNetAmount",net)),
                    E("lineVatRate",E("vatPercentage",percent)), E("lineVatData", Pair("lineVatAmount",tax)))));
        }
        foreach (var t in model.TaxSubtotals)
        {
            Require(t.Percent != null && t.TaxableAmount != null && t.TaxAmount != null, "VAT breakdown required.");
            normal.Add(E("summaryByVatRate", E("vatRate",E("vatPercentage",t.Percent / 100)),
                E("vatRateNetData", Pair("vatRateNetAmount",t.TaxableAmount!.Value)),
                E("vatRateVatData", Pair("vatRateVatAmount",t.TaxAmount!.Value))));
        }
        var totals = model.Totals!;
        normal.Add(Pair("invoiceNetAmount", totals.TaxExclusiveAmount ?? throw new InvalidDataException("Missing net.")),
            Pair("invoiceVatAmount", totals.TaxAmount ?? throw new InvalidDataException("Missing VAT.")));
        var invoice = E("invoice", correction ? E("invoiceReference",E("originalInvoiceNumber", Required(model.ReferencedInvoiceId)),
            E("modifyWithoutMaster",report.WithoutMaster), E("modificationIndex",report.ModificationIndex)) : null,
            E("invoiceHead",Party(model.Seller!,true), Party(model.Buyer!,false),detail), lines,
            E("invoiceSummary",normal,E("summaryGrossData",Pair("invoiceGrossAmount",totals.TaxInclusiveAmount!.Value))));
        return new XDocument(E("InvoiceData",new XAttribute(XNamespace.Xmlns + "base",B.NamespaceName),
            E("invoiceNumber",Required(model.Id)),E("invoiceIssueDate",model.IssueDate!.Value.ToString("yyyy-MM-dd",Inv)),
            E("completenessIndicator",false),E("invoiceMain",invoice)));
    }

    protected override InvoiceDocument Project(XElement root, Fields f)
    {
        var invoice = root.Element(D + "invoiceMain")?.Element(D + "invoice") ??
            throw new InvalidDataException("Use native XML for batch reports.");
        var head = invoice.Element(D + "invoiceHead")!;
        var detail = head.Element(D + "invoiceDetail")!;
        Require((string?)detail.Element(D + "invoiceCategory") == "NORMAL", "Use native XML for non-normal reports.");
        InvoiceParty ReadParty(string prefix)
        {
            var party = head.Element(D + (prefix + "Info"));
            var tax = party?.Descendants(D + (prefix + "TaxNumber")).FirstOrDefault();
            var address = party?.Element(D + (prefix + "Address"))?.Element(B + "simpleAddress");
            return new InvoiceParty(f.Get(party,D + (prefix + "Name")),
                VatId: tax == null ? null : "HU" + f.Get(tax,B + "taxpayerId") + f.Get(tax,B + "vatCode") + f.Get(tax,B + "countyCode"),
                CountryCode: f.Get(address,B + "countryCode"), City: f.Get(address,B + "city"),
                PostalCode: f.Get(address,B + "postalCode"), Street: f.Get(address,B + "additionalAddressDetail"),
                Region: f.Get(address,B + "region"));
        }
        var lines = invoice.Element(D + "invoiceLines")?.Elements(D + "line").Select(row =>
        {
            var amounts = row.Element(D + "lineAmountsNormal");
            var rate = f.Number(amounts?.Element(D + "lineVatRate"),D + "vatPercentage") * 100;
            var unit = (string?)row.Element(D + "unitOfMeasure");
            var code = unit == "OWN" ? f.Get(row,D + "unitOfMeasureOwn") : Units.FirstOrDefault(e => e.Value == unit).Key;
            if (code != null) f.Mark(row.Element(D + "unitOfMeasure"));
            return new InvoiceLine(f.Get(row,D + "lineNumber"),f.Get(row,D + "lineDescription"),
                f.Number(row,D + "quantity"),code,f.Number(row,D + "unitPrice"),
                f.Number(amounts?.Element(D + "lineNetAmountData"),D + "lineNetAmount"),
                rate == null ? null : rate == 0 ? "Z" : "S",rate,"VAT");
        }).ToArray() ?? [];
        var summary = invoice.Element(D + "invoiceSummary")!;
        var normal = summary.Element(D + "summaryNormal") ?? throw new InvalidDataException("Missing normal VAT summary.");
        var taxes = normal.Elements(D + "summaryByVatRate").Select(t =>
        {
            var percent = f.Number(t.Element(D + "vatRate"),D + "vatPercentage") * 100;
            return new InvoiceTaxSubtotal(percent == null ? null : percent == 0 ? "Z" : "S",percent,
                f.Number(t.Element(D + "vatRateNetData"),D + "vatRateNetAmount"),
                f.Number(t.Element(D + "vatRateVatData"),D + "vatRateVatAmount"),"VAT");
        }).ToArray();
        var net = f.Number(normal,D + "invoiceNetAmount");
        var vat = f.Number(normal,D + "invoiceVatAmount");
        var gross = f.Number(summary.Element(D + "summaryGrossData"),D + "invoiceGrossAmount") ?? net + vat;
        var reference = invoice.Element(D + "invoiceReference");
        return new InvoiceDocument
        {
            Syntax = InvoiceSyntax.UblInvoice, TypeCode = reference == null ? "380" : "384",
            ReferencedInvoiceId = f.Get(reference,D + "originalInvoiceNumber"),
            Id = f.Get(root,D + "invoiceNumber"), IssueDate = f.Date(root,D + "invoiceIssueDate"),
            DeliveryDate = f.Date(detail,D + "invoiceDeliveryDate"), DueDate = f.Date(detail,D + "paymentDate"),
            CurrencyCode = f.Get(detail,D + "currencyCode"), Seller = ReadParty("supplier"), Buyer = ReadParty("customer"),
            Lines = lines, TaxSubtotals = taxes, Totals = new(lines.Sum(x => x.NetAmount),net,vat,gross,null,null,null,null,gross)
        };
    }
}
