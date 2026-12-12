// Defines the versioned JSON invoice input and loss-checked XML preparation.

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Numerics;
using System.Globalization;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>A version 1 invoice input. Calculation is opt-in and only accepts uncalculated amounts.</summary>
public sealed record InvoiceJsonInput(string Version, InvoiceDocument Document, bool Calculate = false);

/// <summary>Parses the shared JSON contract and prepares XML without selecting a rule package.</summary>
public static class InvoiceJson
{
    public const int MaximumBytes = 10_000_000;
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 64
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }

    public static InvoiceJsonInput Read(byte[] json) => Read(json, MaximumBytes);

    /// <summary>Reads JSON under an explicit limit, capped by the supported invoice size.</summary>
    public static InvoiceJsonInput Read(byte[] json, int maximumBytes)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (maximumBytes is < 1 or > XmlInputLimits.HardMaxBytes) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        if (json.Length > maximumBytes) throw new JsonException("JSON input exceeds the byte limit.");
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        CheckDuplicates(parsed.RootElement);
        if (parsed.RootElement.ValueKind != JsonValueKind.Object ||
            !parsed.RootElement.TryGetProperty("document", out var document) || document.ValueKind != JsonValueKind.Object ||
            !document.TryGetProperty("syntax", out var syntax) || syntax.ValueKind != JsonValueKind.String ||
            syntax.GetString() is not ("UblInvoice" or "UblCreditNote" or "CrossIndustryInvoice"))
            throw new JsonException("An invoice document with an explicit syntax is required.");
        var input = JsonSerializer.Deserialize<InvoiceJsonInput>(json, Options) ?? throw new JsonException("An invoice input is required.");
        try { CheckInput(input); }
        catch (ArgumentException ex) { throw new JsonException(ex.Message, ex); }
        return input;
    }

    /// <summary>Serializes the versioned contract without calculating or changing invoice values.</summary>
    public static byte[] Write(InvoiceJsonInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckInput(input);
        var json = JsonSerializer.SerializeToUtf8Bytes(input, Options);
        if (json.Length > MaximumBytes) throw new JsonException("JSON output exceeds the byte limit.");
        return json;
    }

    /// <summary>Serializes JSON under an explicit bounded output limit.</summary>
    public static byte[] Write(InvoiceJsonInput input, int maximumBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (maximumBytes is < 1 or > XmlInputLimits.HardMaxBytes) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        CheckInput(input);
        using var output = new BoundedJsonOutput(maximumBytes);
        JsonSerializer.Serialize(output, input, Options);
        return output.ToArray();
    }

    private sealed class BoundedJsonOutput(int maximum) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > maximum - Length) throw new JsonException("JSON output exceeds the byte limit.");
            base.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > maximum - Length) throw new JsonException("JSON output exceeds the byte limit.");
            base.Write(buffer);
        }
        public override void WriteByte(byte value)
        {
            if (Length >= maximum) throw new JsonException("JSON output exceeds the byte limit.");
            base.WriteByte(value);
        }
    }

    /// <summary>Prepares XML and rejects any change to modeled fields. The caller must validate it before release.</summary>
    public static byte[] PrepareXml(InvoiceJsonInput input) => PrepareXmlCore(input, null);

    /// <summary>Prepares and round-trips XML under explicit size and attachment limits.</summary>
    public static byte[] PrepareXml(InvoiceJsonInput input, InvoiceReadLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return PrepareXmlCore(input, limits);
    }

    private static byte[] PrepareXmlCore(InvoiceJsonInput input, InvoiceReadLimits? limits)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckInput(input);
        var document = input.Document ?? throw new ArgumentException("Document is required.", nameof(input));
        if (document.Lines is null || document.Lines.Any(x => x is null || x.Attributes is null || x.Attributes.Any(a => a is null) ||
                x.Adjustments?.Any(a => a is null) == true || x.Classifications?.Any(a => a is null) == true) ||
            document.Adjustments is null || document.Adjustments.Any(x => x is null) ||
            document.TaxSubtotals is null || document.TaxSubtotals.Any(x => x is null) ||
            document.Extensions is null || document.Extensions.Any(x => x is null) ||
            document.SupportingDocuments is null || document.SupportingDocuments.Any(x => x is null) ||
            document.AdditionalInvoiceReferences is null || document.AdditionalInvoiceReferences.Any(x => x is null) ||
            document.AdditionalNotes is null || document.AdditionalNotes.Any(x => x is null) ||
            document.AdditionalNoteSubjectCodes is null || document.AdditionalPayments is null || document.AdditionalPayments.Any(x => x is null) ||
            new[] { document.Seller, document.Buyer }.OfType<InvoiceParty>().Any(x => x.AdditionalIdentifiers is null || x.AdditionalIdentifiers.Any(a => a is null)))
            throw new ArgumentException("Invoice collections must not contain null objects.");
        if (input.Calculate)
        {
            if (document.Lines is null || document.TaxSubtotals is null || document.Adjustments is null ||
                document.Lines.Any(x => x is null || x.NetAmount is not null) ||
                document.TaxSubtotals.Any(x => x is null || x.TaxableAmount is not null || x.TaxAmount is not null) ||
                document.Totals is { } totals && (totals.LineExtensionAmount is not null || totals.TaxExclusiveAmount is not null ||
                    totals.TaxAmount is not null || totals.TaxInclusiveAmount is not null || totals.AllowanceTotalAmount is not null ||
                    totals.ChargeTotalAmount is not null || totals.PayableAmount is not null))
                throw new ArgumentException("Calculation requires uncalculated amounts; supplied booked amounts cannot be replaced.");
            document = InvoiceCalculator.Calculate(document);
        }
        var xml = limits is null ? InvoiceXml.Write(document) : InvoiceXml.Write(document, limits);
        var parsed = limits is null ? InvoiceXml.Read(xml) : InvoiceXml.Read(xml, limits);
        if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0)
            throw new ArgumentException("Generated XML cannot be represented without loss.");
        var losses = InvoiceConverter.CompareModel(document, parsed.Document);
        if (losses.Count != 0)
            throw new ArgumentException("XML serialization changed modeled fields: " + string.Join(", ", losses));
        return xml;
    }

    private static void CheckInput(InvoiceJsonInput input)
    {
        if (input.Version != "1" || input.Document is null) throw new ArgumentException("Unsupported contract version or missing document.");
        var document = input.Document;
        if (document.Syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice) ||
            document.TypeCode is null || document.TypeCode.Length != 3 || !document.TypeCode.All(char.IsAsciiDigit))
            throw new ArgumentException("An invoice syntax and a three-digit document type are required.");
    }

    internal static void CheckDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException("Duplicate JSON property.");
                CheckDuplicates(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var value in element.EnumerateArray()) CheckDuplicates(value);
        else if (element.ValueKind == JsonValueKind.Number)
            CheckExactDecimal(element.GetRawText());
    }

    private static void CheckExactDecimal(string text)
    {
        // System.Decimal parsing can round excess digits. Reject such inputs instead.
        if (text.Length > 128) throw new JsonException("Number exceeds the precision limit.");
        var exponentAt = text.IndexOfAny(['e', 'E']);
        var mantissa = exponentAt < 0 ? text : text[..exponentAt];
        var exponent = 0;
        if (exponentAt >= 0 && (!int.TryParse(text[(exponentAt + 1)..], NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out exponent) || exponent is < -128 or > 128))
            throw new JsonException("Number exponent exceeds the supported range.");
        var dot = mantissa.IndexOf('.');
        var scale = (dot < 0 ? 0 : mantissa.Length - dot - 1) - exponent;
        var digits = mantissa.TrimStart('-').Replace(".", "", StringComparison.Ordinal).TrimStart('0');
        if (digits.Length == 0) return;
        while (scale > 0 && digits.EndsWith('0')) { digits = digits[..^1]; scale--; }
        if (scale < 0)
        {
            if (digits.Length - scale > 29) throw new JsonException("Number exceeds decimal range.");
            digits += new string('0', -scale);
            scale = 0;
        }
        if (scale > 28 || digits.Length > 29 ||
            BigInteger.Parse(digits, CultureInfo.InvariantCulture) > BigInteger.Parse("79228162514264337593543950335", CultureInfo.InvariantCulture))
            throw new JsonException("Number cannot be represented exactly as a decimal.");
    }
}
