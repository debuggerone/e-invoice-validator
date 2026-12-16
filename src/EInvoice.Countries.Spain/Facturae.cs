// Native Facturae batches and monetary checks for both original and corrective invoices.
using System.Xml.Linq;
using EInvoice.Erp;

namespace EInvoice.Countries.Spain;

public sealed record Dir3(string AccountingOffice, string ManagingBody, string ProcessingUnit);
public sealed record SpanishCorrection(string Reason, string Method, DateOnly Start, DateOnly End);
public sealed record SpanishOptions(Dir3? Offices = null, SpanishCorrection? Correction = null, string Language = "es");

public sealed partial class Facturae : NationalInvoice
{
    public const string Namespace = "http://www.facturae.gob.es/formato/Versiones/Facturaev3_2_2.xml";
    public override string Id => "ES-Facturae-3.2.2";
    private readonly NationalXml schema;
    private readonly SpanishOptions options;
    private readonly IReadOnlyDictionary<string,string> reasons;
    private readonly IReadOnlyDictionary<string,string> methods;
    private static readonly Dictionary<string,string> Units = new()
    {
        ["C62"]="01", ["HUR"]="02", ["KGM"]="03", ["LTR"]="04", ["BX"]="06"
    };

    public Facturae(string directory, SpanishOptions? options = null)
    {
        this.options = options ?? new();
        schema = new(directory, SchemaPins.dsig, SchemaPins.facturae);
        var bytes = File.ReadAllBytes(Path.Combine(directory, SchemaPins.facturae.Name));
        if (!System.Security.Cryptography.SHA256.HashData(bytes).AsSpan().SequenceEqual(
                System.Convert.FromHexString(SchemaPins.facturae.Sha256))) throw new InvalidDataException("Unverified Facturae code lists.");
        var xsd = NationalXml.Parse(bytes);
        XNamespace xs = "http://www.w3.org/2001/XMLSchema";
        string[] Values(string type) => xsd.Root!.Elements(xs + "simpleType").Single(t => (string?)t.Attribute("name") == type)
            .Descendants(xs + "enumeration").Select(e => e.Attribute("value")!.Value).ToArray();
        reasons = Values("ReasonCodeType").Zip(Values("ReasonDescriptionType")).ToDictionary(x => x.First, x => x.Second);
        methods = Values("CorrectionMethodType").Zip(Values("CorrectionMethodDescriptionType")).ToDictionary(x => x.First, x => x.Second);
    }

    private Facturae(Facturae source, SpanishOptions options)
    {
        this.options = options;
        schema = source.schema;
        reasons = source.reasons;
        methods = source.methods;
    }

    public Facturae WithOptions(SpanishOptions value) => new(this,value);

    private static decimal Value(XElement parent, string name) =>
        (decimal?)parent.Element(name) ?? throw new InvalidDataException("Missing " + name);

    protected override void Check(XDocument xml)
    {
        Require(xml.Root?.Name == XName.Get("Facturae",Namespace), "ES-ROOT");
        schema.Validate(xml);
        var root = xml.Root!;
        var header = root.Element("FileHeader")!;
        var batch = header.Element("Batch")!;
        var invoices = root.Element("Invoices")!.Elements("Invoice").ToArray();
        Require((string?)header.Element("SchemaVersion") == "3.2.2", "ES-VERSION");
        Require(invoices.Length == (int)batch.Element("InvoicesCount")! &&
            ((string?)header.Element("Modality") == "I") == (invoices.Length == 1), "ES-BATCH-COUNT");
        foreach (var (group, item) in new[] { ("TotalInvoicesAmount","InvoiceTotal"),
            ("TotalOutstandingAmount","TotalOutstandingAmount"), ("TotalExecutableAmount","TotalExecutableAmount") })
            Require(Value(batch.Element(group)!,"TotalAmount") == invoices.Sum(i => Value(i.Element("InvoiceTotals")!,item)), "ES-BATCH-TOTAL");
        foreach (var invoice in invoices)
        {
            var h = invoice.Element("InvoiceHeader")!;
            var corrective = h.Element("Corrective");
            Require(((string?)h.Element("InvoiceClass") is "OR" or "CR") == (corrective != null), "ES-CORRECTION");
            if (corrective != null)
            {
                Require(reasons.GetValueOrDefault(corrective.Element("ReasonCode")!.Value) == (string?)corrective.Element("ReasonDescription") &&
                    methods.GetValueOrDefault(corrective.Element("CorrectionMethod")!.Value) == (string?)corrective.Element("CorrectionMethodDescription"),
                    "ES-CORRECTION-CODES");
                var period = corrective.Element("TaxPeriod")!;
                Require((DateTime)period.Element("StartDate")! <= (DateTime)period.Element("EndDate")!, "ES-TAX-PERIOD");
            }
            Require((string?)batch.Element("InvoiceCurrencyCode") == (string?)invoice.Element("InvoiceIssueData")!.Element("InvoiceCurrencyCode"),"ES-CURRENCY");
            var totals = invoice.Element("InvoiceTotals")!;
            var lines = invoice.Element("Items")!.Elements("InvoiceLine").ToArray();
            foreach (var line in lines)
            {
                var cost = Value(line,"TotalCost");
                Require(Math.Abs(Value(line,"Quantity") * Value(line,"UnitPriceWithoutTax") - cost) <= 0.01m, "ES-COST");
                decimal adjustments = line.Descendants("ChargeAmount").Sum(e => (decimal)e) -
                    line.Descendants("DiscountAmount").Sum(e => (decimal)e);
                Require(Math.Abs(cost + adjustments - Value(line,"GrossAmount")) <= 0.01m, "ES-LINE");
            }
            var gross = Value(totals,"TotalGrossAmount");
            var basis = Value(totals,"TotalGrossAmountBeforeTaxes");
            Require(Math.Abs(lines.Sum(l => Value(l,"GrossAmount")) - gross) <= 0.01m, "ES-GROSS");
            Require(gross - ((decimal?)totals.Element("TotalGeneralDiscounts") ?? 0) +
                ((decimal?)totals.Element("TotalGeneralSurcharges") ?? 0) == basis, "ES-BASE");
            var output = Value(totals,"TotalTaxOutputs");
            var taxes = invoice.Element("TaxesOutputs")!.Elements("Tax").ToArray();
            if (taxes.All(t => (string?)t.Element("TaxTypeCode") == "01" && t.Element("EquivalenceSurcharge") == null &&
                t.Element("SpecialTaxableBase") == null))
            {
                Require(taxes.Sum(t => Value(t.Element("TaxableBase")!,"TotalAmount")) == basis, "ES-VAT-BASE");
                Require(taxes.Sum(t => (decimal?)t.Element("TaxAmount")?.Element("TotalAmount") ?? 0) == output, "ES-VAT-TOTAL");
                foreach (var t in taxes)
                    Require(Math.Abs(Math.Round(Value(t.Element("TaxableBase")!,"TotalAmount") * Value(t,"TaxRate") / 100,2,
                        MidpointRounding.AwayFromZero) - ((decimal?)t.Element("TaxAmount")?.Element("TotalAmount") ?? 0)) <= 0.01m,"ES-VAT");
            }
            Require(basis + output - Value(totals,"TotalTaxesWithheld") == Value(totals,"InvoiceTotal"),"ES-INVOICE-TOTAL");
        }
    }
}
