// Common conversion and loss policy for national XML adapters.
using System.Globalization;
using System.Xml.Linq;
using EInvoice.Core;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Erp;

public sealed record NationalResult(byte[]? Content, IReadOnlyList<string> Losses);
public abstract class NationalInvoice : IInvoiceFormatAdapter
{
    public abstract string Id { get; }
    protected abstract void Check(XDocument xml);
    protected abstract XDocument Generate(InvoiceDocument model);
    protected virtual InvoiceDocument Project(XElement root, Fields fields)
    {
        var parsed = InvoiceXml.Read(NationalXml.Serialize(new XDocument(root)));
        if (!parsed.Succeeded) throw new InvalidDataException("Unable to read invoice XML.");
        fields.UseXmlReaderLosses(parsed.UnsupportedPaths);
        return parsed.Document!;
    }
    protected virtual InvoiceDocument Prepare(InvoiceDocument model) => model;
    protected static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    protected static string Money(decimal? amount) => amount?.ToString("0.00", Inv) ?? throw new InvalidDataException("Missing amount.");
    protected static string Required(string? value) => !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException("Missing mandatory field.");
    protected static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    public XDocument ReadNative(byte[] input)
    {
        var document = NationalXml.Parse(input);
        Check(document);
        return document;
    }

    public byte[] WriteNative(XDocument document)
    {
        var output = NationalXml.Serialize(document);
        ReadNative(output);
        return output;
    }

    public IReadOnlyList<string> Validate(byte[] input)
    {
        try { ReadNative(input); return []; }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or FormatException or OverflowException)
        { return [e.Message]; }
    }

    public InvoiceReadResult Read(byte[] input)
    {
        var root = ReadNative(input).Root!;
        var fields = new Fields();
        var model = Project(root, fields);
        return new(model, fields.Losses(root), []);
    }

    public NationalResult FromModel(InvoiceDocument model, bool allowLossy = false)
    {
        Require(model.Seller != null && model.Buyer != null && model.Totals?.TaxInclusiveAmount != null &&
            model.IssueDate != null && model.Lines is { Count: > 0 } && model.TaxSubtotals is { Count: > 0 },
            "Supply parties, date, lines, taxes and totals.");
        model = Prepare(model);
        var output = WriteNative(Generate(model));
        var replay = Read(output);
        return Result(output, InvoiceConverter.CompareModel(model, replay.Document!), allowLossy);
    }

    public byte[] Write(InvoiceDocument document) => FromModel(document).Content ??
        throw new InvalidDataException("Lossy mapping. Inspect FromModel().Losses.");

    public NationalResult Convert(string operation, byte[] input, bool allowLossy = false)
    {
        if (operation == "from-json") return FromModel(InvoiceJson.Read(input).Document, allowLossy);
        if (operation == "from-xml")
        {
            var source = InvoiceXml.Read(input);
            if (!source.Succeeded) throw new InvalidDataException("Invalid source XML.");
            var result = FromModel(source.Document!, true);
            return Result(result.Content!, source.UnsupportedPaths.Concat(result.Losses), allowLossy);
        }
        var parsed = Read(input);
        var model = parsed.Document!;
        if (!allowLossy && parsed.UnsupportedPaths.Count != 0) return new(null, parsed.UnsupportedPaths);
        if (operation == "json") return Result(InvoiceJson.Write(new("1", model)), parsed.UnsupportedPaths, allowLossy);
        var syntax = operation switch
        {
            "ubl" => model.TypeCode == "381" ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice,
            "cii" => InvoiceSyntax.CrossIndustryInvoice,
            _ => throw new ArgumentException("Unknown conversion.")
        };
        var target = model with { Syntax = syntax };
        var bytes = InvoiceXml.Write(target);
        var replay = InvoiceXml.Read(bytes);
        if (!replay.Succeeded) throw new InvalidDataException("Invalid target XML.");
        return Result(bytes, parsed.UnsupportedPaths.Concat(replay.UnsupportedPaths)
            .Concat(InvoiceConverter.CompareModel(target, replay.Document!)), allowLossy);
    }

    private static NationalResult Result(byte[] bytes, IEnumerable<string> paths, bool allowLossy)
    {
        var losses = paths.Distinct().ToArray();
        return new(allowLossy || losses.Length == 0 ? bytes : null, losses);
    }

    protected sealed class Fields
    {
        private readonly HashSet<XObject> mapped = [];
        private string[]? delegated;
        internal void UseXmlReaderLosses(IReadOnlyList<string> paths) => delegated = paths.ToArray();
        public string? Get(XElement? parent, XName name)
        {
            if (parent?.Element(name) is not { } field) return null;
            mapped.Add(field);
            return field.Value;
        }
        public void Mark(XObject? field) { if (field != null) mapped.Add(field); }
        public decimal? Number(XElement? parent, XName name) => Get(parent, name) is { } s ? decimal.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv) : null;
        public DateOnly? Date(XElement? parent, XName name) => Get(parent, name) is { } s ? DateOnly.ParseExact(s, "yyyy-MM-dd", Inv) : null;
        public string[] Losses(XElement root)
        {
            if (delegated != null) return delegated;
            var paths = new HashSet<string>();
            foreach (var e in root.DescendantsAndSelf())
            {
                string Path() => "/" + string.Join("/", e.AncestorsAndSelf().Reverse().Select(a => a.Name.LocalName));
                if (!e.HasElements && !mapped.Contains(e)) paths.Add(Path());
                foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration && !mapped.Contains(a)))
                    paths.Add(Path() + "/@" + a.Name.LocalName);
            }
            return paths.ToArray();
        }
    }
}
