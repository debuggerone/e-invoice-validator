// Provides the command-line interface for invoice operations.

using System.Text.Json;
using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Edifact;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;

static int Usage(int exitCode = 64)
{
    var output = exitCode == 0 ? Console.Out : Console.Error;
    output.WriteLine("Usage:");
    output.WriteLine("  einvoice inspect <invoice.xml>");
    output.WriteLine("  einvoice edifact-read <invoice|order|raw> <source.edi>");
    output.WriteLine("  einvoice edifact-directory-check <D96A|D22A> <directory.zip> <source.edi> [--external <list.json> <sha256>]...");
    output.WriteLine("  einvoice edifact-write <invoice|order|raw> <request.json> <output.edi>");
    output.WriteLine("  einvoice edifact-from-xml <source.xml> <envelope.json> <output.edi> [--allow-lossy]");
    output.WriteLine("  einvoice edifact-to-xml <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.edi> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml>");
    output.WriteLine("  einvoice compare-rules <old-package-root> <new-package-root> [--human] <invoice.xml> [more invoices...]");
    output.WriteLine("  einvoice validate-signed <rule-package-root> <rule-version> <invoice.xml> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice france-cdar-1.5-check <message.xml> <--public-platform|--other-recipient>");
    output.WriteLine("  einvoice france-cdar-reporting-periods <message.xml> <periods.json>");
    output.WriteLine("  einvoice france-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
    output.WriteLine("  einvoice france-invoice-1.5-amounts <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity-key <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-extensions <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-dates <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-notes <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-text-limits <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-credit-reference <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-group-structure <invoice.xml>");
    output.WriteLine("  einvoice france-bidirectional-1.5-view <invoice.xml> [--group-gross=PATH]");
    output.WriteLine("  einvoice france-invoice-1.5-check <invoice.xml> <--b2c-international|--other-processing> [--seller-listed|--seller-not-listed]");
    output.WriteLine("  einvoice france-multiseller-1.5-check <invoice.xml> [--group-gross=PATH]");
    output.WriteLine("  einvoice france-chorus-pro-1.5-check <invoice.xml> <--directory-listed|--directory-not-listed|--directory-unknown>");
    output.WriteLine("  einvoice france-1.5-invoice <package> <invoice.xml> <--b2c-international|--other-processing> [--b2b|--not-b2b] [--expect-statuses|--no-statuses] [--seller-siren-active|--seller-siren-inactive] [--buyer-siren-active|--buyer-siren-inactive] [--seller-listed|--seller-not-listed] [--seller-franchise|--seller-not-franchise] [--chorus-pro [--buyer-listed|--buyer-not-listed] [--chorus-buyer-siren=SIREN]] [--codelists=PATH --codelists-sha256=SHA256] [--group-gross=PATH] [--note-meanings=PATH] [--required-note-content=PATH] [--business-context=PATH] [--delivery-sirens=PATH] [--invoice-date=YYYY-MM-DD] [--validation-date=YYYY-MM-DD] [--duplicate|--not-duplicate]");
    output.WriteLine("  einvoice france-1.5-cdar <historical-package> <message.xml> <--public-platform|--other-recipient> [--file=NAME] [--sbdh=ID] [--seller-id=ID|--seller-ids=PATH] [--invoice-dates=PATH] [--reporting-periods=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--rejected-emission|--rejected-reception]");
    output.WriteLine("  einvoice france-schema-check <schema-package> <descriptor-sha256> <document.xml>");
    output.WriteLine("  einvoice france-codelist-check <descriptor.json> <descriptor-sha256> <document.xml> [--rejected-emission|--rejected-reception]");
    output.WriteLine("  einvoice rules-sign <rule-package-root> <private-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-verify <rule-package-root> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-init-state <scope> <new-journal-file>");
    return exitCode;
}

static byte[] ReadInput(string path)
{
    const int limit = 40_000_000;
    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (input.Length > limit)
        throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    var bytes = new byte[checked((int)input.Length)];
    int filled = 0, read;
    while (filled < bytes.Length && (read = input.Read(bytes, filled, bytes.Length - filled)) != 0)
        filled += read;
    if (filled < bytes.Length)
    {
        Array.Resize(ref bytes, filled);
        return bytes;
    }
    int next = input.ReadByte();
    if (next < 0)
        return bytes;
    if (bytes.Length == limit)
        throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
    using var output = new MemoryStream();
    output.Write(bytes);
    output.WriteByte((byte)next);
    var buffer = new byte[65536];
    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
    {
        if (output.Length + read > limit)
            throw new InvalidDataException("Invoice input exceeds the 40 MB limit.");
        output.Write(buffer, 0, read);
    }
    return output.ToArray();
}

static IReadOnlyDictionary<string, string> ReadGroupGross(string path, string description = "Group gross")
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException(description + " context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException(description + " context must be a JSON object.");
    var values = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (values.Count >= 10_000 || entry.Value.ValueKind != JsonValueKind.String ||
            !values.TryAdd(entry.Name, entry.Value.GetString()!))
            throw new InvalidDataException("Invalid or duplicate " + description + " context entry.");
    }
    return values;
}

static IReadOnlyDictionary<string, FrenchReportingPeriod15> ReadReportingPeriods(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Reporting period context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Reporting periods must be a JSON object.");
    var periods = new Dictionary<string, FrenchReportingPeriod15>(StringComparer.Ordinal);
    foreach (var item in document.RootElement.EnumerateObject())
    {
        if (periods.Count >= 10_000 || item.Name.Length is 0 or > 256 || item.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid reporting period entry.");
        string? startText = null, endText = null;
        foreach (var field in item.Value.EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Invalid reporting period date.");
            if (field.NameEquals("start") && startText is null) startText = field.Value.GetString();
            else if (field.NameEquals("end") && endText is null) endText = field.Value.GetString();
            else throw new InvalidDataException("Unknown or duplicate reporting period field.");
        }
        if (!DateOnly.TryParseExact(startText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !DateOnly.TryParseExact(endText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || start > end ||
            !periods.TryAdd(item.Name, new(start, end)))
            throw new InvalidDataException("Invalid or duplicate reporting period.");
    }
    return periods;
}

static IReadOnlyDictionary<string, DateOnly> ReadInvoiceDates(string path)
{
    var values = ReadGroupGross(path, "Invoice date");
    var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
    foreach (var (identifier, text) in values)
    {
        if (identifier.Length is 0 or > 256 || !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new InvalidDataException("Invalid invoice-date context.");
        dates.Add(identifier, date);
    }
    return dates;
}

static IReadOnlyDictionary<int, FrenchNoteMeaning> ReadNoteMeanings(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Note classifications exceed their size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note classifications must be a JSON object.");
    var values = new Dictionary<int, FrenchNoteMeaning>();
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (values.Count >= 10_000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            index < 0 || entry.Value.ValueKind != JsonValueKind.String ||
            !Enum.TryParse<FrenchNoteMeaning>(entry.Value.GetString(), false, out var meaning) ||
            !string.Equals(Enum.GetName(meaning), entry.Value.GetString(), StringComparison.Ordinal) || !values.TryAdd(index, meaning))
            throw new InvalidDataException("Invalid or duplicate note classification.");
    }
    return values;
}

static IReadOnlyDictionary<string, bool> ReadRequiredNoteContent(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 10_000) throw new InvalidDataException("Note-content evidence exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Note-content evidence must be a JSON object.");
    var values = new Dictionary<string, bool>(StringComparer.Ordinal);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (entry.Name is not ("PMT" or "PMD" or "AAB") || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !values.TryAdd(entry.Name, entry.Value.GetBoolean()))
            throw new InvalidDataException("Invalid or duplicate note-content evidence.");
    }
    return values;
}

static FrenchBusinessContext15Evidence ReadFrenchBusinessContext(string path, byte[] invoice)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 1_000_000) throw new InvalidDataException("Business context exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
    static Dictionary<string, JsonElement> Fields(JsonElement item, params string[] allowed)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Business context must contain objects.");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in item.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal) || !result.TryAdd(property.Name, property.Value))
                throw new InvalidDataException("Unknown or duplicate business context field.");
        return result;
    }
    static string? OptionalString(Dictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
        if (item.ValueKind != JsonValueKind.String || item.GetString()!.Length > 1024) throw new InvalidDataException("Invalid business context text.");
        return item.GetString();
    }
    static bool? OptionalBool(Dictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
        return item.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new InvalidDataException("Invalid business context flag.") };
    }
    static bool RequiredBool(Dictionary<string, JsonElement> fields, string name) =>
        OptionalBool(fields, name) ?? throw new InvalidDataException("A required business context flag is missing.");
    var fields = Fields(document.RootElement, "validationDate", "invoiceType", "isGoodsSupply", "deliveryAddressDiffers",
        "deliveryAddressLine1", "deliveryCity", "deliveryPostalCode", "deliveryCountry", "depositDateKnownAndDifferent",
        "hasPaymentDueDate", "deliveryDateKnownAndDifferent", "hasDeliveryDateOrPeriod", "lineSellers");
    if (!DateOnly.TryParseExact(OptionalString(fields, "validationDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        throw new InvalidDataException("Invalid business context date.");
    var lines = new List<FrenchBusinessLineSeller15>();
    if (fields.TryGetValue("lineSellers", out var sellers))
    {
        if (sellers.ValueKind != JsonValueKind.Array || sellers.GetArrayLength() > 10_000)
            throw new InvalidDataException("Invalid business context line sellers.");
        foreach (var item in sellers.EnumerateArray())
        {
            var line = Fields(item, "lineId", "billingProcess", "isGroupWithoutParent", "sellerHasVatNumber", "hasLineVatNumber");
            var lineId = OptionalString(line, "lineId");
            if (string.IsNullOrWhiteSpace(lineId)) throw new InvalidDataException("A group seller line ID is required.");
            lines.Add(new(OptionalString(line, "billingProcess"), RequiredBool(line, "isGroupWithoutParent"),
                OptionalBool(line, "sellerHasVatNumber"), RequiredBool(line, "hasLineVatNumber")) { LineId = lineId });
        }
    }
    var hasPaymentDate = OptionalBool(fields, "hasPaymentDueDate") ?? FrenchInvoiceContext15.HasPaymentDueDate(invoice)
        ?? throw new InvalidDataException("The invoice payment date presence could not be established.");
    var hasDeliveryDate = OptionalBool(fields, "hasDeliveryDateOrPeriod") ?? FrenchInvoiceContext15.HasDeliveryDateOrPeriod(invoice)
        ?? throw new InvalidDataException("The invoice delivery date presence could not be established.");
    return new(date, OptionalString(fields, "invoiceType"), OptionalBool(fields, "isGoodsSupply"), OptionalBool(fields, "deliveryAddressDiffers"),
        OptionalString(fields, "deliveryAddressLine1"), OptionalString(fields, "deliveryCity"), OptionalString(fields, "deliveryPostalCode"),
        OptionalString(fields, "deliveryCountry"), OptionalBool(fields, "depositDateKnownAndDifferent"), hasPaymentDate,
        OptionalBool(fields, "deliveryDateKnownAndDifferent"), hasDeliveryDate, lines);
}

static async Task WriteOutputAsync(string path, byte[] content)
{
    var destination = Path.GetFullPath(path);
    var directory = Path.GetDirectoryName(destination)!;
    var temporary = Path.Combine(directory, ".einvoice-" + Guid.NewGuid().ToString("N") + ".tmp");
    try
    {
        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await stream.WriteAsync(content);
            await stream.FlushAsync();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite: true);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
}

static string SafeText(string? value) => new((value ?? "-").Select(c => char.IsControl(c) ? ' ' : c).ToArray());
static string Outcome(Result result) => result.Outcome;
static int ValidationExit(Result result) => result.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };

try
{
    if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
        return Usage(0);
    if (args.Length == 2 && args[0] == "france-invoice-1.5-identity-key")
    {
        var identity = FrenchInvoiceContext15.ReadIdentity(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "duplicate-lookup-identity-only", identity }));
        return identity is null ? 3 : 0;
    }
    if (args.Length == 2 && args[0] == "france-invoice-1.5-extensions")
    {
        var extensions = French15ExtendedReader.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-french-extensions-only", extensions }));
        return 0;
    }
    if (args.Length == 3 && args[0] == "france-cdar-reporting-periods")
    {
        var result = FrenchCdar15Supplement.CheckReportingPeriods(ReadInput(args[1]), ReadReportingPeriods(args[2]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "reporting-period-context-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-reporting-1.5-check")
    {
        DateOnly? controlDate = null;
        if (args.Length == 3)
        {
            if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)) return Usage();
            controlDate = parsedDate;
        }
        var xml = ReadInput(args[1]);
        var result = FrenchReporting15Supplement.CheckXml(xml);
        var timing = controlDate is null ? null : FrenchReporting15Supplement.CheckXmlTiming(xml, controlDate.Value);
        var complete = result.Complete && (timing?.Complete ?? true);
        var issues = result.Issues.Concat(timing?.Issues ?? []).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { scope = controlDate is null ? "selected-reporting-fields-only" : "selected-reporting-fields-and-timing", Complete = complete, Issues = issues }));
        return !complete ? 3 : issues.Length > 0 ? 2 : 0;
    }
    if (args.Length == 4 && args[0] == "france-schema-check")
    {
        var definition = ReadInput(Path.Combine(args[1], "schema-definition.json"));
        var validator = FrenchExchangeSchemaValidator.Load(args[1], definition, args[2]);
        var result = validator.Check(ReadInput(args[3]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "schema-only", result.Complete, result.SchemaConformant, result.Issues }));
        return !result.Complete ? 3 : result.SchemaConformant ? 0 : 2;
    }
    if ((args.Length is 4 or 5) && args[0] == "france-codelist-check")
    {
        if (args.Length == 5 && args[4] is not ("--rejected-emission" or "--rejected-reception")) return Usage();
        bool? rejectedAtEmission = args.Length == 4 ? null : args[4] == "--rejected-emission";
        var lists = French15CodeLists.Load(ReadInput(args[1]), args[2]);
        var result = French15CodeListChecks.Check(ReadInput(args[3]), lists, rejectedAtEmission);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-codelists-only", result.Complete, result.DescriptorSha256, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is >= 4 and <= 23) && args[0] == "france-1.5-invoice" &&
        (args[3] is "--b2c-international" or "--other-processing"))
    {
        bool? listed = null;
        bool? buyerListed = null;
        bool? franchise = null;
        bool? b2b = null;
        bool? expectsStatuses = null;
        bool? sellerSirenActive = null, buyerSirenActive = null;
        bool? duplicate = null;
        DateOnly? invoiceDate = null, validationDate = null;
        var chorus = false;
        string? codeListPath = null, codeListHash = null, groupGrossPath = null, noteMeaningsPath = null, businessContextPath = null, deliverySirensPath = null, noteContentPath = null, chorusBuyerSiren = null;
        foreach (var option in args.Skip(4))
        {
            if (option is "--seller-listed" or "--seller-not-listed")
            {
                if (listed is not null) return Usage();
                listed = option == "--seller-listed";
            }
            else if (option == "--chorus-pro" && !chorus) chorus = true;
            else if (option is "--b2b" or "--not-b2b")
            {
                if (b2b is not null) return Usage();
                b2b = option == "--b2b";
            }
            else if (option is "--expect-statuses" or "--no-statuses")
            {
                if (expectsStatuses is not null) return Usage();
                expectsStatuses = option == "--expect-statuses";
            }
            else if (option is "--seller-siren-active" or "--seller-siren-inactive")
            {
                if (sellerSirenActive is not null) return Usage();
                sellerSirenActive = option == "--seller-siren-active";
            }
            else if (option is "--buyer-siren-active" or "--buyer-siren-inactive")
            {
                if (buyerSirenActive is not null) return Usage();
                buyerSirenActive = option == "--buyer-siren-active";
            }
            else if (option is "--buyer-listed" or "--buyer-not-listed")
            {
                if (buyerListed is not null) return Usage();
                buyerListed = option == "--buyer-listed";
            }
            else if (option is "--seller-franchise" or "--seller-not-franchise")
            {
                if (franchise is not null) return Usage();
                franchise = option == "--seller-franchise";
            }
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
            else if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && groupGrossPath is null) groupGrossPath = option[14..];
            else if (option.StartsWith("--note-meanings=", StringComparison.Ordinal) && noteMeaningsPath is null) noteMeaningsPath = option[16..];
            else if (option.StartsWith("--required-note-content=", StringComparison.Ordinal) && noteContentPath is null) noteContentPath = option[24..];
            else if (option.StartsWith("--chorus-buyer-siren=", StringComparison.Ordinal) && chorusBuyerSiren is null) chorusBuyerSiren = option["--chorus-buyer-siren=".Length..];
            else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessContextPath is null) businessContextPath = option[19..];
            else if (option.StartsWith("--delivery-sirens=", StringComparison.Ordinal) && deliverySirensPath is null) deliverySirensPath = option[18..];
            else if (option.StartsWith("--invoice-date=", StringComparison.Ordinal) && invoiceDate is null &&
                     DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedInvoiceDate)) invoiceDate = parsedInvoiceDate;
            else if (option.StartsWith("--validation-date=", StringComparison.Ordinal) && validationDate is null &&
                     DateOnly.TryParseExact(option[18..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedValidationDate)) validationDate = parsedValidationDate;
            else if (option is "--duplicate" or "--not-duplicate")
            {
                if (duplicate is not null) return Usage();
                duplicate = option == "--duplicate";
            }
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null) || ((buyerListed is not null || chorusBuyerSiren is not null) && !chorus) || (b2b == true && args[3] == "--b2c-international")) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var validator = new French15CompositeValidator(PortableRulePackage.LoadWithIdentity(args[1]));
        var invoiceContext = invoiceDate is null && validationDate is null && duplicate is null ? null : new FrenchInvoiceContext15Evidence(invoiceDate, validationDate, duplicate);
        var invoiceBytes = ReadInput(args[2]);
        var result = validator.CheckInvoice(invoiceBytes, args[3] == "--b2c-international", listed, codeLists, chorus, buyerListed,
            context: invoiceContext, sellerInFranchise: franchise, businessContext: businessContextPath is null ? null : ReadFrenchBusinessContext(businessContextPath, invoiceBytes),
            groupGrossAmounts: groupGrossPath is null ? null : ReadGroupGross(groupGrossPath),
            noteMeanings: noteMeaningsPath is null ? null : ReadNoteMeanings(noteMeaningsPath), processedAsB2B: b2b,
            expectsLifecycleStatuses: expectsStatuses, sellerDirectoryActive: sellerSirenActive, buyerDirectoryActive: buyerSirenActive,
            deliverySirens: deliverySirensPath is null ? null : ReadGroupGross(deliverySirensPath, "Delivery SIREN"),
            requiredNoteContent: noteContentPath is null ? null : ReadRequiredNoteContent(noteContentPath), chorusBuyerSiren: chorusBuyerSiren);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if ((args.Length is >= 4 and <= 13) && args[0] == "france-1.5-cdar" &&
        (args[3] is "--public-platform" or "--other-recipient"))
    {
        string? file = null, sbdh = null, sellerId = null, sellerIdsPath = null, invoiceDatesPath = null, codeListPath = null, codeListHash = null, periodsPath = null;
        bool? rejectedAtEmission = null;
        foreach (var option in args.Skip(4))
        {
            if (option.StartsWith("--file=", StringComparison.Ordinal) && file is null) file = option[7..];
            else if (option.StartsWith("--sbdh=", StringComparison.Ordinal) && sbdh is null) sbdh = option[7..];
            else if (option.StartsWith("--seller-id=", StringComparison.Ordinal) && sellerId is null) sellerId = option[12..];
            else if (option.StartsWith("--seller-ids=", StringComparison.Ordinal) && sellerIdsPath is null) sellerIdsPath = option[13..];
            else if (option.StartsWith("--invoice-dates=", StringComparison.Ordinal) && invoiceDatesPath is null) invoiceDatesPath = option[16..];
            else if (option.StartsWith("--reporting-periods=", StringComparison.Ordinal) && periodsPath is null) periodsPath = option[20..];
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
            else if (option is "--rejected-emission" or "--rejected-reception")
            {
                if (rejectedAtEmission is not null) return Usage();
                rejectedAtEmission = option == "--rejected-emission";
            }
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null) || (rejectedAtEmission is not null && codeListPath is null) || (sellerId is not null && sellerIdsPath is not null)) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var validator = new French15CompositeValidator(PortableRulePackage.LoadWithIdentity(args[1]));
        var periods = periodsPath is null ? null : ReadReportingPeriods(periodsPath);
        var result = validator.CheckCdar(ReadInput(args[2]), args[3] == "--public-platform", file, sbdh, sellerId, codeLists, rejectedAtEmission,
            invoiceDates: invoiceDatesPath is null ? null : ReadInvoiceDates(invoiceDatesPath),
            invoiceSellerIds: sellerIdsPath is null ? null : ReadGroupGross(sellerIdsPath, "Invoice seller"), reportingPeriods: periods);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length == 3 && args[0] == "france-cdar-1.5-check" && (args[2] is "--public-platform" or "--other-recipient"))
    {
        var result = FrenchCdar15Supplement.Check(ReadInput(args[1]), args[2] == "--public-platform");
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if (args.Length == 2 && args[0] == "france-invoice-1.5-amounts")
    {
        var result = FrenchInvoice15AmountSupplement.Check(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "mapped-en16931-amounts-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-bidirectional-1.5-view")
    {
        if (args.Length == 3 && !args[2].StartsWith("--group-gross=", StringComparison.Ordinal)) return Usage();
        var (selfBilled, inverse) = args.Length == 2
            ? FrenchBidirectional15CiiReader.Read(ReadInput(args[1]))
            : FrenchBidirectional15UblReader.Read(ReadInput(args[1]), ReadGroupGross(args[2][14..]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", SelfBilled = selfBilled, Inverse = inverse }));
        return 0;
    }
    if (args.Length == 2 && (args[0] is "france-invoice-1.5-identity" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure"))
    {
        var xml = ReadInput(args[1]);
        var result = args[0] switch
        {
            "france-invoice-1.5-identity" => FrenchInvoice15IdentitySupplement.Check(xml),
            "france-invoice-1.5-dates" => FrenchInvoice15DateSupplement.Check(xml),
            "france-invoice-1.5-text-limits" => FrenchInvoice15TextLimits.Check(xml),
            "france-invoice-1.5-credit-reference" => FrenchInvoice15CreditReference.Check(xml),
            "france-invoice-1.5-group-structure" => FrenchMultiSeller15Structure.Check(xml),
            _ => FrenchInvoice15NotesSupplement.Check(xml)
        };
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-multiseller-1.5-check")
    {
        if (args.Length == 3 && !args[2].StartsWith("--group-gross=", StringComparison.Ordinal)) return Usage();
        var result = FrenchMultiSeller15Supplement.Check(ReadInput(args[1]), args.Length == 3 ? ReadGroupGross(args[2][14..]) : null);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-multiseller-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if ((args.Length is 3 or 4) && args[0] == "france-invoice-1.5-check" &&
        (args[2] is "--b2c-international" or "--other-processing") &&
        (args.Length == 3 || (args[3] is "--seller-listed" or "--seller-not-listed")))
    {
        var xml = ReadInput(args[1]);
        var amount = FrenchInvoice15AmountSupplement.Check(xml);
        var business = FrenchInvoice15BusinessSupplement.Check(xml);
        var vat = FrenchVatRate15Supplement.Check(xml, args[2] == "--b2c-international");
        bool? listed = args.Length == 3 ? null : args[3] == "--seller-listed";
        var singleTaxable = FrenchSingleTaxableEntity15Supplement.Check(xml, listed);
        var complete = amount.Complete && business.Complete && vat.Complete && singleTaxable.Complete;
        var issues = amount.Issues.Concat(business.Issues).Concat(vat.Issues).Concat(singleTaxable.Issues).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", Complete = complete, Issues = issues }));
        return !complete ? 3 : issues.Length > 0 ? 2 : 0;
    }
    if (args.Length == 3 && args[0] == "france-chorus-pro-1.5-check" &&
        (args[2] is "--directory-listed" or "--directory-not-listed" or "--directory-unknown"))
    {
        bool? listed = args[2] switch { "--directory-listed" => true, "--directory-not-listed" => false, _ => null };
        var result = FrenchChorusPro15Supplement.Check(ReadInput(args[1]), listed);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Any(i => i.Severity == "error") ? 2 : 0;
    }
    if (args.Length == 3 && args[0] == "rules-init-state")
    {
        FileRuleActivationState.Initialize(Path.GetFullPath(args[2]), args[1]);
        Console.WriteLine("Rule activation state initialized.");
        return 0;
    }
    if (args.Length >= 4 && args[0] == "edifact-directory-check")
    {
        if (!Enum.TryParse<EdifactDirectory>(args[1], true, out var directory) || directory is not (EdifactDirectory.D96A or EdifactDirectory.D22A)) return Usage();
        if ((args.Length - 4) % 3 != 0 || (args.Length - 4) / 3 > 256) return Usage();
        var external = new List<EdifactExternalCodeList>();
        for (var i = 4; i < args.Length; i += 3)
        {
            if (args[i] != "--external") return Usage();
            external.Add(EdifactExternalCodeList.Load(args[i + 1], args[i + 2]));
        }
        var rules = EdifactDirectoryRules.Load(args[2], directory);
        var result = rules.Validate(ReadInput(args[3]), external);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Issues.Any(x => x.Severity == "error") ? 2 : result.Complete ? 0 : 3;
    }
    if (args.Length == 3 && args[0] == "edifact-read" && args[1] is "invoice" or "order" or "raw")
    {
        var bytes = ReadInput(args[2]);
        if (args[1] == "invoice")
        {
            var result = EdifactInvoic.Read(bytes);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Succeeded ? 0 : 2;
        }
        if (args[1] == "order")
        {
            var orderResult = EdifactOrders.Read(bytes);
            Console.WriteLine(JsonSerializer.Serialize(orderResult));
            return orderResult.Succeeded ? 0 : 2;
        }
        var raw = EdifactRaw.Read(bytes);
        Console.WriteLine(JsonSerializer.Serialize(raw));
        return raw.Succeeded ? 0 : 2;
    }
    if (args.Length == 4 && args[0] == "edifact-write" && args[1] is "invoice" or "order" or "raw")
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
        var request = ReadInput(args[2]);
        EdifactWriteResult result;
        if (args[1] == "invoice")
        {
            var invoice = JsonSerializer.Deserialize<EdifactInvoiceWriteRequest>(request, options) ?? throw new InvalidDataException("Missing invoice request.");
            result = EdifactInvoic.Write(invoice.Document, invoice.Envelope, invoice.AllowLossy);
        }
        else if (args[1] == "order")
        {
            var order = JsonSerializer.Deserialize<EdifactOrderWriteRequest>(request, options) ?? throw new InvalidDataException("Missing order request.");
            result = EdifactOrders.Write(order.Order, order.Envelope, order.AllowLossy);
        }
        else result = EdifactRaw.Write(JsonSerializer.Deserialize<EdifactMessage>(request, options) ?? throw new InvalidDataException("Missing interchange."));
        if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues })); return 2; }
        await WriteOutputAsync(args[3], result.Data!);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues }));
        return 0;
    }
    if (args.Length is 4 or 5 && args[0] == "edifact-from-xml")
    {
        if (args.Length == 5 && args[4] != "--allow-lossy") return Usage();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
        var envelope = JsonSerializer.Deserialize<EdifactEnvelope>(ReadInput(args[2]), options) ?? throw new InvalidDataException("Missing envelope.");
        var result = EdifactConversion.FromXml(ReadInput(args[1]), envelope, args.Length == 5);
        if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues })); return 2; }
        await WriteOutputAsync(args[3], result.Data!);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues }));
        return 0;
    }
    if (args.Length is 4 or 5 && args[0] == "edifact-to-xml")
    {
        if (!Enum.TryParse<InvoiceSyntax>(args[1], true, out var target) || target is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice) || (args.Length == 5 && args[4] != "--allow-lossy")) return Usage();
        var result = EdifactConversion.ToXml(ReadInput(args[2]), target, args.Length == 5);
        if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues })); return 2; }
        await WriteOutputAsync(args[3], result.Xml!);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.Issues }));
        return 0;
    }

    if (args.Length == 2 && args[0] == "inspect")
    {
        var result = InvoiceXml.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result.Document is null ? 2 : 0;
    }

    if ((args.Length == 4 || args.Length == 5) && args[0] == "convert")
    {
        if (!Enum.GetNames<InvoiceSyntax>().Contains(args[1], StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<InvoiceSyntax>(args[1], ignoreCase: true, out var syntax))
            return Usage();
        var allowLossy = args.Length == 5 && args[4] == "--allow-lossy";
        if (args.Length == 5 && !allowLossy)
            return Usage();
        var converted = EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2]), syntax, allowLossy);
        if (!converted.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new
            {
                converted.Losses,
                converted.Issues
            }, new JsonSerializerOptions { WriteIndented = true }));
            return 2;
        }
        await WriteOutputAsync(args[3], converted.Xml!);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            output = Path.GetFullPath(args[3]),
            converted.Losses
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    if (args.Length == 4 && args[0] == "rules-sign")
    {
        var privatePath = Path.GetFullPath(args[2]);
        var outputPath = Path.GetFullPath(args[3]);
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var packagePrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1])) + Path.DirectorySeparatorChar;
        if (outputPath.Equals(privatePath, pathComparison) || outputPath.StartsWith(packagePrefix, pathComparison))
            throw new InvalidDataException("Signature output must be outside the package and distinct from the private key.");
        if (!File.Exists(privatePath))
            throw new FileNotFoundException("Private key file not found.", privatePath);
        if ((File.GetAttributes(privatePath) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Private key file must not be a symbolic link or reparse point.");
        using var key = RSA.Create();
        key.ImportFromPem(File.ReadAllText(privatePath));
        if (key.KeySize < 2048)
            throw new InvalidDataException("RSA key must be at least 2048 bits.");
        byte[] manifest;
        using (var stream = File.OpenRead(Path.Combine(args[1], "manifest.json")))
        {
            if (stream.Length > 16_000_000)
                throw new InvalidDataException("Manifest exceeds byte limit.");
            manifest = new byte[checked((int)stream.Length)];
            stream.ReadExactly(manifest);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Manifest changed while reading.");
        }
        var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        // Verify the exact signed manifest and every declared asset before emitting a signature.
        _ = PortableRulePackage.LoadSigned(args[1], key, signature);
        await WriteOutputAsync(args[3], signature);
        Console.WriteLine("Rule package signed.");
        return 0;
    }
    if (args.Length == 4 && args[0] == "rules-verify")
    {
        using var key = RSA.Create();
        var pem = File.ReadAllText(args[2]);
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a public key PEM.");
        key.ImportFromPem(pem);
        _ = PortableRulePackage.LoadSigned(args[1], key, File.ReadAllBytes(args[3]));
        Console.WriteLine("Rule package signature and assets verified.");
        return 0;
    }

    if (args.Length >= 4 && args[0] == "compare-rules")
    {
        var human = args[3] == "--human";
        var files = args.Skip(human ? 4 : 3).ToArray();
        if (files.Length is < 1 or > 1000)
            throw new ArgumentException("Between one and 1000 invoice paths are required per invocation.");
        var comparison = new RuleUpdateComparison(args[1], args[2]);
        var exit = 0;
        foreach (var path in files)
        {
            try
            {
                var compared = comparison.Compare(ReadInput(path));
                if (human)
                {
                    Console.WriteLine($"{SafeText(path)} [{compared.InvoiceSha256}]: {Outcome(compared.OldResult)} -> {Outcome(compared.NewResult)}");
                    Console.WriteLine($"  {SafeText(compared.OldPackage.Standard)} {SafeText(compared.OldPackage.Version)} ({compared.OldPackage.ManifestSha256}) -> {SafeText(compared.NewPackage.Version)} ({compared.NewPackage.ManifestSha256})");
                    Console.WriteLine($"  profile: {SafeText(compared.Profile?.SpecificationId)}; process: {SafeText(compared.Profile?.ProcessId)}");
                    if (compared.Findings is null) Console.WriteLine("  Finding comparison unavailable: at least one evaluation stopped early.");
                    else
                    {
                        foreach (var issue in compared.Findings.Added) Console.WriteLine($"  + {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                        foreach (var issue in compared.Findings.Removed) Console.WriteLine($"  - {SafeText(issue.Rule)} {SafeText(issue.Severity)} {SafeText(issue.Location)} {SafeText(issue.Message)}");
                        foreach (var change in compared.Findings.SeverityChanged) Console.WriteLine($"  ~ {SafeText(change.Before.Rule)} {SafeText(change.Before.Severity)} -> {SafeText(change.After.Severity)} {SafeText(change.After.Location)} {SafeText(change.After.Message)}");
                    }
                }
                else
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        input = path,
                        oldOutcome = Outcome(compared.OldResult),
                        newOutcome = Outcome(compared.NewResult),
                        comparison = compared
                    }));
                exit = Math.Max(exit, Math.Max(ValidationExit(compared.OldResult), ValidationExit(compared.NewResult)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (human) Console.WriteLine($"{SafeText(path)}: incomplete ({ex.GetType().Name})");
                else Console.WriteLine(JsonSerializer.Serialize(new { input = path, outcome = "incomplete", error = ex.GetType().Name }));
                exit = 3;
            }
        }
        return exit;
    }

    if (args.Length == 6 && args[0] == "validate-signed")
    {
        using var key = RSA.Create();
        var pem = File.ReadAllText(args[4]);
        if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a public key PEM.");
        key.ImportFromPem(pem);
        var sdk = EInvoiceSdk.FromSignedRulePackage(args[1], key, File.ReadAllBytes(args[5]));
        var invoice = ReadInput(args[3]);
        var result = sdk.Validate(invoice, args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Complete,
            result.IsValid,
            outcome = Outcome(result),
            result.Issues,
            guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null)
        }, new JsonSerializerOptions { WriteIndented = true }));
        return ValidationExit(result);
    }

    if (args.Length == 4 && args[0] == "validate")
    {
        var sdk = EInvoiceSdk.FromRulePackage(args[1]);
        var invoice = ReadInput(args[3]);
        var result = sdk.Validate(invoice, args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Complete,
            result.IsValid,
            outcome = Outcome(result),
            result.Issues,
            guidance = result.Issues.Select(issue => DiagnosticGuidance.Find(issue, result.Profile)).Where(advice => advice is not null)
        }, new JsonSerializerOptions { WriteIndented = true }));
        return ValidationExit(result);
    }

    return Usage();
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is CryptographicException || ex is JsonException || ex is System.Xml.XmlException || ex is System.Xml.Schema.XmlSchemaException)
{
    if (args.Length > 0 && (args[0] is "validate" or "validate-signed" or "compare-rules" or "france-cdar-1.5-check" or "france-cdar-reporting-periods" or "france-reporting-1.5-check" or "france-bidirectional-1.5-view" or "france-invoice-1.5-amounts" or "france-invoice-1.5-identity" or "france-invoice-1.5-identity-key" or "france-invoice-1.5-extensions" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure" or "france-invoice-1.5-check" or "france-multiseller-1.5-check" or "france-chorus-pro-1.5-check" or "france-1.5-invoice" or "france-1.5-cdar" or "france-schema-check" or "france-codelist-check"))
    {
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
        Console.Error.WriteLine(ex.Message);
        return 3;
    }
    Console.Error.WriteLine(ex.Message);
    return 2;
}
