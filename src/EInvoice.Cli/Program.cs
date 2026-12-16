// Provides the command-line interface for invoice operations.

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Security.Cryptography;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.Edifact;
using EInvoice.SDK.Hybrid;
using EInvoice.SDK.Batch;
using EInvoice.SDK.Provisioning;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.Rendering;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using EInvoice.Validation;

static int Usage(int exitCode = 64)
{
    var output = exitCode == 0 ? Console.Out : Console.Error;
    output.WriteLine("Usage:");
    output.WriteLine("  einvoice oioubl <oioubl-package> from-json <input> <output> --sellerHouse=12 --buyerHouse=7");
    output.WriteLine("  einvoice switzerland - <from-json|pdf|read|validate|render> <input> [output] [--language=de]");
    output.WriteLine("  Regional commands: " + string.Join(", ", NationalOptions.RegionNames.Order()));
    output.WriteLine("  einvoice <region> <peppol-package> <validate|from-json|from-xml|json|ubl|cii> <input> [output] [--allow-lossy]");
    output.WriteLine("  einvoice <italy|hungary|romania|spain|austria> <schema-directory> <validate|from-json|from-xml|json|ubl|cii> <input> [output] [--allow-lossy] [--key=value]");
    output.WriteLine("  einvoice poland <schema-directory> <validate|from-json|from-xml|json|ubl|cii|credit-note|send|inbox|status|list|download|upo> <input-or-ids> [output] [--allow-lossy]");
    output.WriteLine("  einvoice inspect <invoice.xml> [--large-input]");
    output.WriteLine("  einvoice edifact-read <invoice|order|raw> <source.edi>");
    output.WriteLine("  einvoice edifact-directory-check <D96A|D22A> <directory.zip> <source.edi> [--external <list.json> <sha256>]...");
    output.WriteLine("  einvoice edifact-eancom-check <source.edi>");
    output.WriteLine("  einvoice edifact-write <invoice|order|raw> <request.json> <output.edi>");
    output.WriteLine("  einvoice edifact-from-xml <source.xml> <envelope.json> <output.edi> [--allow-lossy]");
    output.WriteLine("  einvoice edifact-to-xml <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.edi> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy] [--large-input]");
    output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml> [--large-input] [--manifest-sha256=SHA256] [--explain-amounts] [--language=de|en]");
    output.WriteLine("  einvoice issue-xml <rule-package-root> <rule-version> <invoice.json|-> <output.xml|->");
    output.WriteLine("  einvoice issue-pdf <rule-package-root> <rule-version> <invoice.json|-> <output.pdf|-> <profile> <icc> <font> <qpdf> <verapdf> <work-directory> [--culture=NAME] [--design=Classic|Modern|Compact]");
    output.WriteLine("  einvoice issue-existing-pdf <rule-package-root> <rule-version> <invoice.json|-> <source.pdf> <output.pdf|-> <profile> <icc> <ghostscript> <qpdf> <verapdf> <pdftotext> <work-directory>");
    output.WriteLine("  einvoice embed-pdf <rule-package-root> <rule-version> <invoice.json|-> <template.pdf> <output.pdf|-> <profile> <qpdf> <verapdf> <work-directory>");
    output.WriteLine("  einvoice issue-xml-batch <rule-package-root> <rule-version> <batch.json|-> <output.json|-> [--large-input]");
    output.WriteLine("  einvoice compare-pdf <invoice.pdf|-> <culture> <qpdf> <verapdf> <pdftotext> <work-directory> [3a|3b|3u] [factur-x|germany]");
    output.WriteLine("  einvoice extract-pdf <invoice.pdf|-> <invoice.xml|-> <qpdf> <verapdf> <work-directory> [3a|3b|3u] [factur-x|germany]");
    output.WriteLine("  einvoice render-html <xml|pdf> <input|-> <output.html|-> [culture] [3a|3b|3u] [factur-x|germany]");
    output.WriteLine("  einvoice setup|update <cache> <bundle.zip|https-url> <sha256> <runtime-profile> [...]");
    output.WriteLine("  einvoice rollback <cache>");
    output.WriteLine("  einvoice doctor <rule-package-root|cache>");
    output.WriteLine("  einvoice validate <cache> <invoice.xml> [--version=VERSION]");
    output.WriteLine("  einvoice provision-offline <bundle.zip> <sha256> <new-destination>");
    output.WriteLine("  einvoice offline <installed-assets> <profile-relative-path> <work-directory> <command> [arguments...]");
    output.WriteLine("  einvoice kosit <java> <jar> -s <configuration.zip> -o <directory> <invoice.xml>");
    output.WriteLine("  einvoice repair <package> <invoice.xml> [source-sha256 manifest-sha256 change-ids new-output.xml]");
    output.WriteLine("  einvoice compare-portfolio <old> <new> <file-list> <output> [parallelism max-rejections max-severity-changes max-additions]");
    output.WriteLine("  einvoice compare-rules <old-package-root> <new-package-root> [--human] <invoice.xml> [more invoices...]");
    output.WriteLine("  einvoice validate-signed <rule-package-root> <rule-version> <invoice.xml> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice france-1.4-invoice <package> <invoice.xml> <--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE> [--payment-date=YYYY-MM-DD] [--context=PATH]");
    output.WriteLine("  einvoice france-cdar-1.5-check <message.xml> <--public-platform|--other-recipient>");
    output.WriteLine("  einvoice france-cdar-1.4 <prepared-package> <message.xml> [--invoice-evidence=PATH] [--transport-evidence=PATH] [--anomaly-evidence=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--reason-lists=PATH --reason-lists-sha256=SHA256] [--transition-evidence=PATH --transition-policy=PATH] [--party-policy=PATH]");
    output.WriteLine("  einvoice france-cdar-reporting-periods <message.xml> <periods.json>");
    output.WriteLine("  einvoice france-reporting-1.5-create <10.1|10.2|10.3|10.4> <request.json> <report.xml> [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
    output.WriteLine("  einvoice france-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
    output.WriteLine("  einvoice france-transaction-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
    output.WriteLine("  einvoice france-transaction-reporting-1.5-composite <report.xml> --control-date=YYYY-MM-DD <--seller-declaration|--other-declaration> [--prior-identities=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--tax-currencies=PATH] [--vat-options=PATH] [--delivery-context=PATH] [--source-profiles=PATH] [--registration-context=PATH] [--invoice-context=PATH] [--foreign-context=PATH] [--declarant-context=PATH] [--eco-note-context=PATH] [--numbering-context=PATH] [--timestamp-context=PATH] [--creation-context=PATH] [--transmission-history=PATH] [--public-platform-context=PATH] [--margin-context=PATH] [--legal-fields-context=PATH] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
    output.WriteLine("  einvoice france-payment-reporting-1.5-check <report.xml> --control-date=YYYY-MM-DD");
    output.WriteLine("  einvoice france-reporting-1.4-transmission-check <report.xml>");
    output.WriteLine("  einvoice france-reporting-1.4-package <bundle-dir> <report.xml> [--payment-currencies=PATH] [--tax-currencies=PATH] [--invoice-context=PATH] [--vat-options=PATH] [--control-date=YYYY-MM-DD] [--declarant-context=PATH] [--registration-context=PATH] [--invoice-history=PATH] [--transmission-history=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--eco-note-context=PATH] [--legal-fields-context=PATH] [--delivery-context=PATH] [--delivery-date-context=PATH] [--time-basis-context=PATH] [--creation-context=PATH] [--foreign-context=PATH] [--margin-context=PATH] [--numbering-context=PATH] [--business-context=PATH]");
    output.WriteLine("  einvoice france-payment-reporting-1.5-composite <report.xml> --control-date=YYYY-MM-DD [--tax-currencies=PATH] [--declarant-context=PATH] [--timestamp-context=PATH] [--creation-context=PATH] [--transmission-history=PATH] [--public-platform-context=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
    output.WriteLine("  einvoice france-invoice-1.5-amounts <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-identity-key <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-extensions <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-dates <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-notes <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-text-limits <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-cardinality <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-payable <invoice.xml>");
    output.WriteLine("  France directory evidence may include --seller-legal-siren=SIREN and --buyer-legal-siren=SIREN.");
    output.WriteLine("  einvoice france-invoice-1.5-extended-totals <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-group-totals <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-credit-reference <invoice.xml>");
    output.WriteLine("  einvoice france-invoice-1.5-correction <invoice.xml> [--evidence=PATH]");
    output.WriteLine("  The france-1.5-invoice command also accepts --correction-evidence=PATH.");
    output.WriteLine("  einvoice france-invoice-1.5-group-structure <invoice.xml>");
    output.WriteLine("  einvoice france-bidirectional-1.5-view <invoice.xml> [--group-gross=PATH] [--large-input]");
    output.WriteLine("  einvoice france-invoice-1.5-check <invoice.xml> <--b2c-international|--other-processing> [--seller-listed|--seller-not-listed]");
    output.WriteLine("  einvoice france-multiseller-1.5-check <invoice.xml> [--group-gross=PATH]");
    output.WriteLine("  einvoice france-grouped-invoice-to-report-1.5 <invoice.xml> <context.json> [--source-schema=DIR --source-schema-sha256=SHA256] [--target-schema=DIR --target-schema-sha256=SHA256]");
    output.WriteLine("  einvoice france-invoice-to-report-1.5 <invoice.xml> <context.json> [--source-schema=DIR --source-schema-sha256=SHA256] [--target-schema=DIR --target-schema-sha256=SHA256]");
    output.WriteLine("  einvoice france-chorus-pro-1.5-check <invoice.xml> <--directory-listed|--directory-not-listed|--directory-unknown> [--directory-evidence=<json>] [--buyer-siren=<siren>] [--large-input]");
    output.WriteLine("  einvoice france-multiseller-1.5-view <invoice.xml> [--group-gross=PATH] [--large-input]");
output.WriteLine("  einvoice france-1.5-invoice <package> <invoice.xml> <--b2c-international|--other-processing> [--large-input] [--b2b|--not-b2b] [--expect-statuses|--no-statuses] [--seller-siren-active|--seller-siren-inactive|--seller-directory-evidence=PATH] [--buyer-siren-active|--buyer-siren-inactive|--buyer-directory-evidence=PATH] [--seller-listed|--seller-not-listed] [--seller-franchise|--seller-not-franchise] [--chorus-pro [--buyer-listed|--buyer-not-listed] [--chorus-buyer-siren=SIREN] [--chorus-directory=PATH]] [--codelists=PATH --codelists-sha256=SHA256] [--group-gross=PATH] [--note-meanings=PATH | --note-meanings-evidence=PATH] [--required-note-content=PATH | --required-note-content-evidence=PATH] [--business-context=PATH] [--delivery-sirens=PATH] [--currency-precision=CODE:DIGITS] [--currency-precision-list=PATH --currency-precision-sha256=SHA256] [--vat-inclusive-lines=PATH] [--price-change-evidence=PATH] [--adjustment-meaning-evidence=PATH] [--effective-price-evidence=PATH] [--typed-price-vat-evidence=PATH] [--vat-breakdown-evidence=PATH] [--vat-inclusive-adjustments=PATH] [--vat-inclusive-total=PATH] [--accounting-vat-evidence=PATH] [--vat-category-evidence=PATH] [--card-date-evidence=PATH] [--invoice-date=YYYY-MM-DD] [--validation-date=YYYY-MM-DD] [--actual-payment-date=YYYY-MM-DD] [--duplicate|--not-duplicate] [--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
    output.WriteLine("  einvoice france-1.5-cdar <historical-package> <message.xml> <--public-platform|--other-recipient> [--large-input] [--file=NAME] [--sbdh=ID] [--transport-evidence=PATH] [--seller-id=ID|--seller-ids=PATH] [--invoice-dates=PATH] [--invoice-evidence=PATH] [--reporting-periods=PATH] [--status-subject=SUBJECT] [--reference-context=PATH] [--platform-context=PATH] [--sender-public-platform|--sender-not-public-platform] [--reason-evidence=PATH] [--timestamp-cet|--timestamp-not-cet|--status-time-cet|--status-time-not-cet] [--status-time-context=PATH] [--transition-evidence=PATH --transition-policy=PATH] [--paris-timestamps=PATH] [--b2g|--not-b2g] [--codelists=PATH --codelists-sha256=SHA256] [--rejected-emission|--rejected-reception] [--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
    output.WriteLine("  einvoice france-schema-check <schema-package> <descriptor-sha256> <document.xml> [--large-input]");
    output.WriteLine("  einvoice france-codelist-check <descriptor.json> <descriptor-sha256> <document.xml> [--rejected-emission|--rejected-reception]");
    output.WriteLine("  einvoice rules-sign <rule-package-root> <private-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-verify <rule-package-root> <public-key.pem> <signature-file>");
    output.WriteLine("  einvoice rules-init-state <scope> <new-journal-file>");
    return exitCode;
}

static bool IsIssuanceCommand(string[] arguments)
{
    if (arguments.Length == 0) return false;
    var command = arguments[0] == "offline" && arguments.Length > 4 ? arguments[4] : arguments[0];
    return command is "issue-xml" or "issue-xml-batch" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf";
}

static int IssuanceUsage()
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = "usage", message = "Invalid issuance arguments; see --help for command syntax." }));
    return 64;
}

static byte[] ReadInput(string path, int limit = 40_000_000)
{
    if (limit is < 1 or > XmlInputLimits.HardMaxBytes) throw new ArgumentOutOfRangeException(nameof(limit));
    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    if (input.Length > limit)
        throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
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
        throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
    using var output = new MemoryStream();
    output.Write(bytes);
    output.WriteByte((byte)next);
    var buffer = new byte[65536];
    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
    {
        if (output.Length + read > limit)
            throw new InvalidDataException($"Input exceeds the {limit}-byte limit.");
        output.Write(buffer, 0, read);
    }
    return output.ToArray();
}

static LoadedRulePackage LoadFrenchPackage(string packagePath, string? publicKeyPath, string? signaturePath, string? manifestHash)
{
    if (manifestHash is not null)
    {
        if (publicKeyPath is not null || signaturePath is not null) throw new InvalidDataException("Choose a manifest hash or a signature.");
        return PortableRulePackage.LoadWithTrustedManifestHash(packagePath, manifestHash);
    }
    if (publicKeyPath is null && signaturePath is null) return PortableRulePackage.LoadWithIdentity(packagePath);
    if (publicKeyPath is null || signaturePath is null) throw new InvalidDataException("Both a public key and signature are required.");
    var pem = System.Text.Encoding.UTF8.GetString(ReadInput(publicKeyPath, 64_000));
    if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new InvalidDataException("Expected a public key PEM.");
    using var key = RSA.Create();
    key.ImportFromPem(pem);
    return PortableRulePackage.LoadSignedWithIdentity(packagePath, key, ReadInput(signaturePath, 64_000));
}

static async Task<byte[]> ReadStandardInputAsync(int maximum)
{
    var configured = Environment.GetEnvironmentVariable("EINVOICE_STDIN_TIMEOUT_SECONDS");
    var seconds = 30;
    if (configured is not null && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 1 or > 300))
        throw new InvalidDataException("EINVOICE_STDIN_TIMEOUT_SECONDS must be between 1 and 300.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
    using var input = Console.OpenStandardInput();
    using var buffer = new MemoryStream();
    var chunk = new byte[65536];
    int count;
    while ((count = await input.ReadAsync(chunk.AsMemory(), deadline.Token).AsTask().WaitAsync(deadline.Token)) != 0)
    {
        if (buffer.Length + count > maximum) throw new InvalidDataException("Input exceeds its byte limit.");
        buffer.Write(chunk, 0, count);
    }
    return buffer.ToArray();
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

static FrenchCdar15ReasonEvidence ReadCdarReasonEvidence(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Reason evidence must be an object.");
    string? hash = null;
    List<FrenchCdar15ReasonEventEvidence>? entries = null;
    var topFields = new HashSet<string>(StringComparer.Ordinal);
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (!topFields.Add(field.Name)) throw new InvalidDataException("Duplicate reason evidence property.");
        if (field.NameEquals("inputSha256") && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("events") && field.Value.ValueKind == JsonValueKind.Array)
        {
            entries = [];
            var keys = new HashSet<(string, string, string)>();
            foreach (var item in field.Value.EnumerateArray())
            {
                if (entries.Count >= 10000 || item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid reason event.");
                var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var property in item.EnumerateObject())
                    if (!fields.TryAdd(property.Name, property.Value)) throw new InvalidDataException("Duplicate reason event property.");
                string Required(string name) => fields.Remove(name, out var value) && value.ValueKind == JsonValueKind.String &&
                    value.GetString() is { Length: > 0 and <= 256 } text && !string.IsNullOrWhiteSpace(text)
                    ? text : throw new InvalidDataException("Invalid reason event " + name + ".");
                bool? Optional(string name)
                {
                    if (!fields.Remove(name, out var value)) return null;
                    if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invalid reason event " + name + ".");
                    return value.GetBoolean();
                }
                string? OptionalString(string name)
                {
                    if (!fields.Remove(name, out var value)) return null;
                    if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 and <= 256 } text || string.IsNullOrWhiteSpace(text))
                        throw new InvalidDataException("Invalid reason event " + name + ".");
                    return text;
                }
                IReadOnlyList<string>? OptionalCodes(string name)
                {
                    if (!fields.Remove(name, out var value)) return null;
                    if (value.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid reason event " + name + ".");
                    var values = new List<string>();
                    var unique = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var codeElement in value.EnumerateArray())
                    {
                        if (values.Count >= 10000 || codeElement.ValueKind != JsonValueKind.String || codeElement.GetString() is not { Length: > 0 and <= 128 } code ||
                            string.IsNullOrWhiteSpace(code) || !unique.Add(code)) throw new InvalidDataException("Invalid reason event " + name + ".");
                        values.Add(code);
                    }
                    return values;
                }
                var reference = Required("referenceId");
                var sequence = OptionalString("sequence") ?? "";
                var reason = OptionalString("reasonCode") ?? "";
                if (sequence.Length == 0 && reason.Length > 0) throw new InvalidDataException("Reason evidence requires a detail sequence.");
                var anomaly = OptionalString("anomalyKind") switch
                {
                    null => (FrenchCdarAnomalyKind?)null,
                    "functional" => FrenchCdarAnomalyKind.Functional,
                    "application" => FrenchCdarAnomalyKind.Application,
                    _ => throw new InvalidDataException("Invalid reason event anomalyKind.")
                };
                var anomalySource = OptionalString("anomalySource") switch
                {
                    null => (FrenchCdarAnomalySource?)null,
                    "flow1" => FrenchCdarAnomalySource.Flow1,
                    "flow10" => FrenchCdarAnomalySource.Flow10,
                    "invoice-lifecycle-flow6" => FrenchCdarAnomalySource.InvoiceLifecycleFlow6,
                    "directory-flow13" => FrenchCdarAnomalySource.DirectoryFlow13,
                    "other" => FrenchCdarAnomalySource.Other,
                    _ => throw new InvalidDataException("Invalid reason event anomalySource.")
                };
                var entry = new FrenchCdar15ReasonEventEvidence(reference, sequence, reason,
                    Optional("orderProvidedBeforeInvoicing"), Optional("referenceIdentified"),
                    Optional("referenceContractuallyRequiredAndAbsent"), Optional("referenceIncorrect"),
                    Optional("recipientListedWithoutActivePlatform"), Optional("transmissionPrevented"),
                    Optional("senderIsB2gPlatform"), Optional("rejectedAtEmission"), Optional("invoiceIsB2g"))
                {
                    EmittedByPublicPlatform = Optional("emittedByPublicPlatform"),
                    AddressedToPublicPlatform = Optional("addressedToPublicPlatform"),
                    IsCurrentStatus = Optional("isCurrentStatus"),
                    AnomalyKind = anomaly,
                    AnomalySource = anomalySource,
                    NoteSubjectCode = OptionalString("noteSubjectCode"),
                    LifecycleRefersToInvoice = Optional("lifecycleRefersToInvoice"),
                    ErrorMessageMatchesSubject = Optional("errorMessageMatchesSubject"),
                    DirectorySubjectIdentifiesIteration = Optional("directorySubjectIdentifiesIteration"),
                    DirectoryContentIdentifiesFieldAndRule = Optional("directoryContentIdentifiesFieldAndRule"),
                    DirectoryMessageIncludedWhenAvailable = Optional("directoryMessageIncludedWhenAvailable"),
                    SubjectIdentifiesInvalidFiles = Optional("subjectIdentifiesInvalidFiles"),
                    SenderReasonPolicyId = OptionalString("senderReasonPolicyId"),
                    SenderAllowedReasonCodes = OptionalCodes("senderAllowedReasonCodes"),
                    SenderReasonListComplete = Optional("senderReasonListComplete")
                };
                if (fields.Count != 0 || !keys.Add((reference, sequence, reason))) throw new InvalidDataException("Unknown or duplicate reason event.");
                entries.Add(entry);
            }
        }
        else throw new InvalidDataException("Unknown or invalid reason evidence property.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || entries is null) throw new InvalidDataException("Invalid reason evidence identity.");
    return new FrenchCdar15ReasonEvidence(hash, entries);
}

static FrenchCorrection15Evidence ReadCorrectionEvidence(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
    static void RejectDuplicates(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in item.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate correction evidence field.");
                RejectDuplicates(property.Value);
            }
        }
        else if (item.ValueKind == JsonValueKind.Array)
            foreach (var value in item.EnumerateArray()) RejectDuplicates(value);
    }
    RejectDuplicates(document.RootElement);
    var options = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, MaxDepth = 8
    };
    options.Converters.Add(new JsonStringEnumConverter<FrenchNegativeInvoicePurpose>(allowIntegerValues: false));
    return JsonSerializer.Deserialize<FrenchCorrection15Evidence>(bytes, options) ?? throw new InvalidDataException("Missing correction evidence.");
}

static FrenchOrdinaryInvoiceReporting15Context ReadOrdinaryReportingContext(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
    void CheckDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject())
            {
                if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate reporting context field.");
                CheckDuplicates(item.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
    }
    CheckDuplicates(document.RootElement);
    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 8 };
    return JsonSerializer.Deserialize<FrenchOrdinaryInvoiceReporting15Context>(bytes, options) ?? throw new InvalidDataException("Missing reporting context.");
}

static FrenchGroupedInvoiceReporting15Context ReadGroupedReportingContext(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
    void CheckDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject())
            {
                if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate grouped reporting context field.");
                CheckDuplicates(item.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
    }
    CheckDuplicates(document.RootElement);
    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 16 };
    return JsonSerializer.Deserialize<FrenchGroupedInvoiceReporting15Context>(bytes, options) ?? throw new InvalidDataException("Missing grouped reporting context.");
}

static IReadOnlyCollection<FrenchInvoiceIdentity> ReadPriorInvoiceIdentities(string path)
{
    var bytes = ReadInput(path, 8_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Prior identities must be a JSON array.");
    var identities = new HashSet<FrenchInvoiceIdentity>();
    foreach (var item in document.RootElement.EnumerateArray())
    {
        if (identities.Count >= 100_000 || item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid prior invoice identity.");
        string? invoiceNumber = null, sellerSiren = null;
        int? invoiceYear = null;
        foreach (var field in item.EnumerateObject())
        {
            if (field.NameEquals("invoiceNumber") && invoiceNumber is null && field.Value.ValueKind == JsonValueKind.String) invoiceNumber = field.Value.GetString();
            else if (field.NameEquals("invoiceYear") && invoiceYear is null && field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out var year)) invoiceYear = year;
            else if (field.NameEquals("sellerSiren") && sellerSiren is null && field.Value.ValueKind == JsonValueKind.String) sellerSiren = field.Value.GetString();
            else throw new InvalidDataException("Unknown, invalid or duplicate prior identity field.");
        }
        if (string.IsNullOrWhiteSpace(invoiceNumber) || invoiceNumber.Length > 35 || invoiceNumber[0] == ' ' || invoiceNumber[^1] == ' ' ||
            invoiceNumber.Contains("  ", StringComparison.Ordinal) || invoiceNumber.Any(c => c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '-' or '+' or '_' or '/')) ||
            invoiceYear is < 2000 or > 2099 or null ||
            sellerSiren is null || sellerSiren.Length != 9 || sellerSiren.Any(c => c is < '0' or > '9') ||
            !identities.Add(new FrenchInvoiceIdentity(invoiceNumber, invoiceYear.Value, sellerSiren)))
            throw new InvalidDataException("Invalid or duplicate prior invoice identity.");
    }
    return identities;
}

static FrenchReportingTaxCurrencyEvidence ReadTaxCurrencies(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Tax currency evidence must be an object.");
    string? hash = null;
    Dictionary<int, string>? currencies = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("currencyByGroup") && currencies is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            currencies = new Dictionary<int, string>();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (currencies.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                    entry.Name != index.ToString(CultureInfo.InvariantCulture) || entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not string code ||
                    code.Length != 3 || code.Any(c => c is < 'A' or > 'Z') || !currencies.TryAdd(index, code))
                    throw new InvalidDataException("Invalid or duplicate tax currency entry.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate tax currency field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || currencies is null)
        throw new InvalidDataException("Tax currency evidence is incomplete.");
    return new FrenchReportingTaxCurrencyEvidence(hash, currencies);
}

static FrenchReportingRegistrationEvidence ReadReportingRegistration(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Registration evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingRegistrationContext>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                    entry.Name != index.ToString(CultureInfo.InvariantCulture) || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid registration evidence group.");
                FrenchReportingRegistrationParty? seller = null, buyer = null;
                FrenchReportingAggregateSellerBinding? aggregateSellerBinding = null;
                bool? aggregateIsB2C = null, aggregateSellerSirenPresent = null;
                string? aggregateSellerSiren = null;
                foreach (var party in entry.Value.EnumerateObject())
                {
                    if (party.NameEquals("aggregateIsB2C") && aggregateIsB2C is null && party.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False))
                    {
                        aggregateIsB2C = party.Value.GetBoolean();
                        continue;
                    }
                    if (party.NameEquals("aggregateSellerSiren") && aggregateSellerSiren is null && party.Value.ValueKind == JsonValueKind.String)
                    {
                        aggregateSellerSiren = party.Value.GetString() ?? throw new InvalidDataException("Invalid aggregate seller SIREN.");
                        continue;
                    }
                    if (party.NameEquals("aggregateSellerSirenPresent") && aggregateSellerSirenPresent is null && party.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False))
                    {
                        aggregateSellerSirenPresent = party.Value.GetBoolean();
                        continue;
                    }
                    if (party.NameEquals("aggregateSellerBinding") && aggregateSellerBinding is null && party.Value.ValueKind == JsonValueKind.Object)
                    {
                        string? source = null;
                        int? invoiceGroupIndex = null;
                        foreach (var binding in party.Value.EnumerateObject())
                        {
                            if (binding.NameEquals("source") && source is null && binding.Value.ValueKind == JsonValueKind.String) source = binding.Value.GetString();
                            else if (binding.NameEquals("invoiceGroupIndex") && invoiceGroupIndex is null && binding.Value.ValueKind == JsonValueKind.Number && binding.Value.TryGetInt32(out var groupIndex) && groupIndex >= 0) invoiceGroupIndex = groupIndex;
                            else throw new InvalidDataException("Invalid or duplicate aggregate seller binding field.");
                        }
                        if ((source == "issuer" && invoiceGroupIndex is null) || (source == "invoiceSeller" && invoiceGroupIndex is not null))
                            aggregateSellerBinding = new(source!, invoiceGroupIndex);
                        else throw new InvalidDataException("Invalid aggregate seller binding.");
                        continue;
                    }
                    if (party.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid registration party.");
                    bool? liable = null, known = null;
                    string? assessedSiren = null;
                    foreach (var fact in party.Value.EnumerateObject())
                    {
                        if (fact.NameEquals("assessedSiren") && assessedSiren is null && fact.Value.ValueKind == JsonValueKind.String)
                        {
                            assessedSiren = fact.Value.GetString() ?? throw new InvalidDataException("Invalid assessed SIREN.");
                            continue;
                        }
                        if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Registration facts must be boolean.");
                        if (fact.NameEquals("subjectToFrenchVat") && liable is null) liable = fact.Value.GetBoolean();
                        else if (fact.NameEquals("reportedSirenKnownToInsee") && known is null) known = fact.Value.GetBoolean();
                        else throw new InvalidDataException("Unknown or duplicate registration fact.");
                    }
                    if (liable is null && known is null && assessedSiren is null) throw new InvalidDataException("Empty registration party.");
                    var value = new FrenchReportingRegistrationParty(liable, known) { AssessedSiren = assessedSiren };
                    if (party.NameEquals("seller") && seller is null) seller = value;
                    else if (party.NameEquals("buyer") && buyer is null) buyer = value;
                    else throw new InvalidDataException("Unknown or duplicate registration party.");
                }
                if ((seller is null && buyer is null && aggregateIsB2C is null && aggregateSellerSiren is null && aggregateSellerSirenPresent is null && aggregateSellerBinding is null) ||
                    !groups.TryAdd(index, new FrenchReportingRegistrationContext(seller, buyer, aggregateIsB2C, aggregateSellerSiren) { AggregateSellerSirenPresent = aggregateSellerSirenPresent, AggregateSellerBinding = aggregateSellerBinding }))
                    throw new InvalidDataException("Empty or duplicate registration group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate registration evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("Registration evidence is incomplete.");
    return new FrenchReportingRegistrationEvidence(hash, groups);
}

static FrenchReportingLegalFieldsEvidence ReadReportingLegalFields(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Legal field evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingLegalFieldsContext>? groups = null;
    var allowed = new HashSet<string>(StringComparer.Ordinal) { "TT-201", "TT-33", "TT-34", "TT-36", "TT-38", "TT-41", "TT-42", "TT-43" };
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid legal field group.");
                bool? isB2B = null, complete2026 = null, complete2027 = null;
                Dictionary<string, bool>? fields = null;
                List<FrenchReportingLegalOccurrence>? occurrences = null;
                foreach (var fact in entry.Value.EnumerateObject())
                {
                    if (fact.NameEquals("isInternationalB2B") && isB2B is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) isB2B = fact.Value.GetBoolean();
                    else if (fact.NameEquals("requiredFields") && fields is null && fact.Value.ValueKind == JsonValueKind.Object)
                    {
                        fields = new(StringComparer.Ordinal);
                        foreach (var requirement in fact.Value.EnumerateObject())
                            if (!allowed.Contains(requirement.Name) || requirement.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !fields.TryAdd(requirement.Name, requirement.Value.GetBoolean())) throw new InvalidDataException("Unknown, invalid or duplicate legal field obligation.");
                    }
                    else if (fact.NameEquals("occurrences2026Complete") && complete2026 is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) complete2026 = fact.Value.GetBoolean();
                    else if (fact.NameEquals("occurrences2027Complete") && complete2027 is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) complete2027 = fact.Value.GetBoolean();
                    else if (fact.NameEquals("requiredOccurrences") && occurrences is null && fact.Value.ValueKind == JsonValueKind.Array)
                    {
                        occurrences = new();
                        foreach (var occurrence in fact.Value.EnumerateArray())
                        {
                            if (occurrences.Count >= 10000 || occurrence.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid legal occurrence.");
                            string? occurrenceField = null;
                            int? occurrenceIndex = null, subIndex = null;
                            foreach (var part in occurrence.EnumerateObject())
                            {
                                if (part.NameEquals("field") && occurrenceField is null && part.Value.ValueKind == JsonValueKind.String) occurrenceField = part.Value.GetString();
                                else if (part.NameEquals("index") && occurrenceIndex is null && part.Value.ValueKind == JsonValueKind.Number && part.Value.TryGetInt32(out var n) && n is >= 0 and < 10000) occurrenceIndex = n;
                                else if (part.NameEquals("subIndex") && subIndex is null && part.Value.ValueKind == JsonValueKind.Number && part.Value.TryGetInt32(out var m) && m is >= 0 and < 10000) subIndex = m;
                                else throw new InvalidDataException("Unknown, invalid or duplicate occurrence field.");
                            }
                            var valid = occurrenceField is "TT-26" or "TT-27" or "TT-30" or "TG-16" or "TG-17" or "TG-18" or "TT-58" or "TT-59" or "TT-31" or "TG-20" or "TG-21" or "TG-24" or "TT-61" or "TT-61-0" or "TT-61-1";
                            var indexed = occurrenceField is not ("TG-16" or "TG-17" or "TG-18");
                            var subIndexed = occurrenceField is "TT-61" or "TT-61-0" or "TT-61-1";
                            var value = new FrenchReportingLegalOccurrence(occurrenceField!, occurrenceIndex, subIndex);
                            if (!valid || indexed != (occurrenceIndex is not null) || subIndexed != (subIndex is not null) || occurrences.Contains(value)) throw new InvalidDataException("Invalid or duplicate occurrence selector.");
                            occurrences.Add(value);
                        }
                    }
                    else throw new InvalidDataException("Unknown, invalid or duplicate legal field fact.");
                }
                if ((isB2B is null && fields is null && complete2026 is null && complete2027 is null && occurrences is null) || !groups.TryAdd(index, new FrenchReportingLegalFieldsContext(isB2B, fields) { Occurrences2026Complete = complete2026, Occurrences2027Complete = complete2027, RequiredOccurrences = occurrences })) throw new InvalidDataException("Empty or duplicate legal field group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate legal field evidence.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null) throw new InvalidDataException("Legal field evidence is incomplete.");
    return new FrenchReportingLegalFieldsEvidence(hash, groups);
}

static FrenchReportingTimestampEvidence ReadReportingTimestamp(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 3 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Timestamp evidence must be an object.");
    string? hash = null, localTimestamp = null;
    bool? usesParisTime = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("localTimestamp") && localTimestamp is null && field.Value.ValueKind == JsonValueKind.String) localTimestamp = field.Value.GetString();
        else if (field.NameEquals("usesParisTime") && usesParisTime is null && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) usesParisTime = field.Value.GetBoolean();
        else throw new InvalidDataException("Unknown, invalid or duplicate timestamp evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
        !DateTime.TryParseExact(localTimestamp, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || usesParisTime is null)
        throw new InvalidDataException("Timestamp evidence is incomplete or invalid.");
    return new FrenchReportingTimestampEvidence(hash, localTimestamp!, usesParisTime.Value);
}

static FrenchReportingNumberingEvidence ReadReportingNumbering(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Numbering evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingNumberingContext>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid numbering evidence group.");
                bool? mandated = null, compliant = null;
                string? agentRoot = null;
                foreach (var fact in entry.Value.EnumerateObject())
                {
                    if (fact.NameEquals("isMandated") && mandated is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) mandated = fact.Value.GetBoolean();
                    else if (fact.NameEquals("statutoryNumberingCompliant") && compliant is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) compliant = fact.Value.GetBoolean();
                    else if (fact.NameEquals("agentRoot") && agentRoot is null && fact.Value.ValueKind == JsonValueKind.String) agentRoot = fact.Value.GetString();
                    else throw new InvalidDataException("Unknown, invalid or duplicate numbering fact.");
                }
                if ((mandated is null && compliant is null && agentRoot is null) || (agentRoot is not null && (string.IsNullOrWhiteSpace(agentRoot) || agentRoot.Length > 35)) ||
                    !groups.TryAdd(index, new FrenchReportingNumberingContext(mandated, agentRoot, compliant)))
                    throw new InvalidDataException("Empty, invalid or duplicate numbering group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate numbering evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null) throw new InvalidDataException("Numbering evidence is incomplete.");
    return new FrenchReportingNumberingEvidence(hash, groups);
}

static FrenchReportingEcoNoteEvidence ReadReportingEcoNotes(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Environmental-tax note evidence must be an object.");
    string? hash = null;
    Dictionary<int, bool>? notes = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("isEnvironmentalTaxByNote") && notes is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            notes = new();
            foreach (var entry in field.Value.EnumerateObject())
                if (notes.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                    entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !notes.TryAdd(index, entry.Value.GetBoolean()))
                    throw new InvalidDataException("Invalid or duplicate environmental-tax note fact.");
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate environmental-tax evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || notes is null) throw new InvalidDataException("Environmental-tax evidence is incomplete.");
    return new FrenchReportingEcoNoteEvidence(hash, notes);
}

static FrenchReportingDeclarantEvidence ReadReportingDeclarant(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 3 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Declarant evidence must be an object.");
    string? hash = null, siren = null;
    bool? known = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("siren") && siren is null && field.Value.ValueKind == JsonValueKind.String) siren = field.Value.GetString();
        else if (field.NameEquals("knownToInsee") && known is null && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) known = field.Value.GetBoolean();
        else throw new InvalidDataException("Unknown, invalid or duplicate declarant evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || siren is null || siren.Length != 9 || siren.Any(c => c is < '0' or > '9') || known is null)
        throw new InvalidDataException("Declarant evidence is incomplete or invalid.");
    return new FrenchReportingDeclarantEvidence(hash, siren, known.Value);
}

static FrenchReportingForeignEvidence ReadReportingForeign(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 6 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Foreign identity evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingForeignContext>? groups = null;
    Dictionary<string, bool>? registryMatches = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid foreign identity group.");
                FrenchReportingForeignParty? seller = null, buyer = null;
                foreach (var party in entry.Value.EnumerateObject())
                {
                    if (party.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid foreign identity party.");
                    string? country = null, name = null;
                    foreach (var fact in party.Value.EnumerateObject())
                    {
                        if (fact.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Foreign identity facts must be strings.");
                        if (fact.NameEquals("country") && country is null) country = fact.Value.GetString();
                        else if (fact.NameEquals("legalName") && name is null) name = fact.Value.GetString();
                        else throw new InvalidDataException("Unknown or duplicate foreign identity fact.");
                    }
                    if (country is null || country.Length != 2 || country.Any(c => c is < 'A' or > 'Z') || string.IsNullOrWhiteSpace(name))
                        throw new InvalidDataException("Foreign identity party is incomplete.");
                    var value = new FrenchReportingForeignParty(country, name);
                    if (party.NameEquals("seller") && seller is null) seller = value;
                    else if (party.NameEquals("buyer") && buyer is null) buyer = value;
                    else throw new InvalidDataException("Unknown or duplicate foreign identity party.");
                }
                if ((seller is null && buyer is null) || !groups.TryAdd(index, new FrenchReportingForeignContext(seller, buyer)))
                    throw new InvalidDataException("Empty or duplicate foreign identity group.");
            }
        }
        else if (field.NameEquals("registryMatches") && registryMatches is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            registryMatches = new(StringComparer.Ordinal);
            foreach (var entry in field.Value.EnumerateObject())
                if (registryMatches.Count >= 10000 || !(entry.Name.StartsWith("0228:", StringComparison.Ordinal) || entry.Name.StartsWith("0229:", StringComparison.Ordinal)) ||
                    entry.Name.Length <= 5 || entry.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || !registryMatches.TryAdd(entry.Name, entry.Value.GetBoolean()))
                    throw new InvalidDataException("Unknown, invalid or duplicate foreign registry fact.");
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate foreign identity evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("Foreign identity evidence is incomplete.");
    return new FrenchReportingForeignEvidence(hash, groups) { RegistryMatches = registryMatches };
}

static FrenchReportingInvoiceContextEvidence ReadReportingInvoiceContext(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invoice context evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingInvoiceContext>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid invoice context group.");
                bool? deposit = null, opted = null, required = null;
                foreach (var fact in entry.Value.EnumerateObject())
                {
                    if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invoice context facts must be boolean.");
                    if (fact.NameEquals("depositDateKnownAndDifferent") && deposit is null) deposit = fact.Value.GetBoolean();
                    else if (fact.NameEquals("sellerOptedForDebits") && opted is null) opted = fact.Value.GetBoolean();
                    else if (fact.NameEquals("vatDueDateLegallyRequired") && required is null) required = fact.Value.GetBoolean();
                    else throw new InvalidDataException("Unknown or duplicate invoice context fact.");
                }
                if ((deposit is null && opted is null && required is null) || !groups.TryAdd(index, new FrenchReportingInvoiceContext(deposit, opted, required)))
                    throw new InvalidDataException("Empty or duplicate invoice context group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate invoice context field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("Invoice context evidence is incomplete.");
    return new FrenchReportingInvoiceContextEvidence(hash, groups);
}

static FrenchReportingVatOptionEvidence ReadVatOptions(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("VAT option evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingVatOptionContext>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new Dictionary<int, FrenchReportingVatOptionContext>();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid VAT option group.");
                bool? isService = null, opted = null;
                foreach (var fact in entry.Value.EnumerateObject())
                {
                    if (fact.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("VAT option facts must be boolean.");
                    if (fact.NameEquals("isServiceOrMixed") && isService is null) isService = fact.Value.GetBoolean();
                    else if (fact.NameEquals("sellerOptedForDebits") && opted is null) opted = fact.Value.GetBoolean();
                    else throw new InvalidDataException("Unknown or duplicate VAT option fact.");
                }
                if (isService is null && opted is null || !groups.TryAdd(index, new FrenchReportingVatOptionContext(isService, opted)))
                    throw new InvalidDataException("Empty or duplicate VAT option group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate VAT option field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("VAT option evidence is incomplete.");
    return new FrenchReportingVatOptionEvidence(hash, groups);
}

static FrenchReportingDeliveryEvidence ReadReportingDelivery(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Delivery evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingDeliveryContext>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new Dictionary<int, FrenchReportingDeliveryContext>();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid reporting delivery group.");
                bool? isService = null, differs = null, dateKnown = null;
                int? lineIndex = null;
                List<int?>? locationLineIndexes = null;
                foreach (var fact in entry.Value.EnumerateObject())
                {
                    if (fact.NameEquals("isServiceOnly") && isService is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) isService = fact.Value.GetBoolean();
                    else if (fact.NameEquals("deliveryDiffersFromBilling") && differs is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) differs = fact.Value.GetBoolean();
                    else if (fact.NameEquals("deliveryDateKnownAndDifferent") && dateKnown is null && fact.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) dateKnown = fact.Value.GetBoolean();
                    else if (fact.NameEquals("lineIndex") && lineIndex is null && fact.Value.ValueKind == JsonValueKind.Number && fact.Value.TryGetInt32(out var line) && line >= 0) lineIndex = line;
                    else if (fact.NameEquals("locationLineIndexes") && locationLineIndexes is null && fact.Value.ValueKind == JsonValueKind.Array)
                    {
                        locationLineIndexes = new();
                        foreach (var item in fact.Value.EnumerateArray())
                        {
                            int? selected = null;
                            if (item.ValueKind != JsonValueKind.Null)
                            {
                                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var selectedLine) || selectedLine < 0) throw new InvalidDataException("Invalid delivery location selector.");
                                selected = selectedLine;
                            }
                            if (locationLineIndexes.Count >= 10000 || locationLineIndexes.Contains(selected)) throw new InvalidDataException("Duplicate or excessive delivery location selectors.");
                            locationLineIndexes.Add(selected);
                        }
                        if (locationLineIndexes.Count == 0) throw new InvalidDataException("Delivery location selectors cannot be empty.");
                    }
                    else throw new InvalidDataException("Unknown, invalid or duplicate delivery fact.");
                }
                if ((lineIndex is not null && locationLineIndexes is not null) || (isService is null && differs is null && dateKnown is null) || !groups.TryAdd(index, new FrenchReportingDeliveryContext(isService, differs, lineIndex) { DeliveryDateKnownAndDifferent = dateKnown, LocationLineIndexes = locationLineIndexes }))
                    throw new InvalidDataException("Empty or duplicate delivery group.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate delivery evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("Reporting delivery evidence is incomplete.");
    return new FrenchReportingDeliveryEvidence(hash, groups);
}

static FrenchReportingProfileEvidence ReadReportingProfiles(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Source profile evidence must be an object.");
    string? hash = null;
    Dictionary<int, FrenchReportingSourceProfile>? groups = null;
    foreach (var field in document.RootElement.EnumerateObject())
    {
        if (field.NameEquals("inputSha256") && hash is null && field.Value.ValueKind == JsonValueKind.String) hash = field.Value.GetString();
        else if (field.NameEquals("byGroup") && groups is null && field.Value.ValueKind == JsonValueKind.Object)
        {
            groups = new Dictionary<int, FrenchReportingSourceProfile>();
            foreach (var entry in field.Value.EnumerateObject())
            {
                if (groups.Count >= 10000 || !int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 ||
                    entry.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) throw new InvalidDataException("Invalid source profile entry.");
                var profile = entry.Value.ValueKind == JsonValueKind.Null ? null : entry.Value.GetString();
                if (profile is not null && (string.IsNullOrWhiteSpace(profile) || profile.Length > 1024) ||
                    !groups.TryAdd(index, new FrenchReportingSourceProfile(profile))) throw new InvalidDataException("Invalid or duplicate source profile entry.");
            }
        }
        else throw new InvalidDataException("Unknown, invalid or duplicate source profile evidence field.");
    }
    if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || groups is null)
        throw new InvalidDataException("Source profile evidence is incomplete.");
    return new FrenchReportingProfileEvidence(hash, groups);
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

static IReadOnlyDictionary<int, FrenchCdarTransportEvidence15> ReadCdarTransportEvidence(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Transport evidence must be a JSON object.");
    var entries = new Dictionary<int, FrenchCdarTransportEvidence15>();
    foreach (var item in document.RootElement.EnumerateObject())
    {
        if (entries.Count >= 10_000 || !int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ||
            position <= 0 || item.Name != position.ToString(CultureInfo.InvariantCulture) || item.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid transport evidence position.");
        bool? envelope = null;
        string? file = null, sbdh = null;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in item.Value.EnumerateObject())
        {
            if (!fields.Add(field.Name)) throw new InvalidDataException("Duplicate transport evidence field.");
            if (field.NameEquals("hasSbdhEnvelope") && (field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False))
                envelope = field.Value.GetBoolean();
            else if (field.NameEquals("originalFileName") && field.Value.ValueKind == JsonValueKind.String) file = field.Value.GetString();
            else if (field.NameEquals("sbdhInstanceId") && field.Value.ValueKind == JsonValueKind.String) sbdh = field.Value.GetString();
            else throw new InvalidDataException("Unknown or invalid transport evidence field.");
        }
        if ((file?.Length ?? 0) > 10_000 || (sbdh?.Length ?? 0) > 10_000 || !entries.TryAdd(position, new(envelope, file, sbdh)))
            throw new InvalidDataException("Invalid or duplicate transport evidence.");
    }
    return entries;
}

static IReadOnlyDictionary<int, FrenchCdarInvoiceEvidence15> ReadCdarInvoiceEvidence(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invoice evidence must be a JSON object.");
    var entries = new Dictionary<int, FrenchCdarInvoiceEvidence15>();
    foreach (var item in document.RootElement.EnumerateObject())
    {
        if (entries.Count >= 10_000 || !int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ||
            position <= 0 || item.Name != position.ToString(CultureInfo.InvariantCulture) || item.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid invoice evidence position.");
        DateOnly? date = null;
        string? seller = null;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in item.Value.EnumerateObject())
        {
            if (!fields.Add(field.Name) || field.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Duplicate or invalid invoice evidence field.");
            if (field.NameEquals("issueDate") && DateOnly.TryParseExact(field.Value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) date = parsed;
            else if (field.NameEquals("sellerLegalIdentifier")) seller = field.Value.GetString();
            else throw new InvalidDataException("Unknown or invalid invoice evidence field.");
        }
        if ((seller?.Length ?? 0) > 256 || !entries.TryAdd(position, new(date, seller))) throw new InvalidDataException("Invalid or duplicate invoice evidence.");
    }
    return entries;
}

static IReadOnlyDictionary<string, bool> ReadCdarParisEvidence(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 2 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Timestamp evidence must be a JSON object.");
    var entries = new Dictionary<string, bool>(StringComparer.Ordinal);
    foreach (var item in document.RootElement.EnumerateObject())
        if (entries.Count >= 10_000 || item.Name.Length is 0 or > 100 || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !entries.TryAdd(item.Name, item.Value.GetBoolean())) throw new InvalidDataException("Invalid or duplicate timestamp evidence.");
    return entries;
}

static byte[] ReadCdarContextJson(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
    static void Check(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in value.EnumerateObject())
            {
                if (!names.Add(field.Name)) throw new InvalidDataException("Duplicate CDAR context field.");
                Check(field.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Check(item);
    }
    Check(document.RootElement);
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("CDAR context must be an object.");
    foreach (var property in new[] { "references", "priorByReference" })
    if (document.RootElement.TryGetProperty(property, out var references) && references.ValueKind == JsonValueKind.Object)
        foreach (var item in references.EnumerateObject())
            if (!int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) || position <= 0 ||
                item.Name != position.ToString(CultureInfo.InvariantCulture)) throw new InvalidDataException("Invalid CDAR reference position.");
    return bytes;
}

static JsonSerializerOptions CdarContextOptions()
{
    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 8 };
    options.Converters.Add(new JsonStringEnumConverter<FrenchStatusSubject>(allowIntegerValues: false));
    options.Converters.Add(new ReadOnlyStringSetJsonConverter());
    return options;
}

static FrenchCdarReferenceEvidence15 ReadCdarReferenceContext(string path)
{
    var evidence = JsonSerializer.Deserialize<FrenchCdarReferenceEvidence15>(ReadCdarContextJson(path), CdarContextOptions())
        ?? throw new InvalidDataException("Missing CDAR reference evidence.");
    if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
        evidence.References is null || evidence.References.Count > 10_000 || !Enum.IsDefined(evidence.Subject))
        throw new InvalidDataException("Invalid CDAR reference evidence.");
    return evidence;
}

static FrenchCdarPlatformEvidence15 ReadCdarPlatformContext(string path)
{
    var evidence = JsonSerializer.Deserialize<FrenchCdarPlatformEvidence15>(ReadCdarContextJson(path), CdarContextOptions())
        ?? throw new InvalidDataException("Missing CDAR platform evidence.");
    if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
        evidence.SenderPlatformId is not { Length: 4 } || !evidence.SenderPlatformId.All(char.IsAsciiDigit))
        throw new InvalidDataException("Invalid CDAR platform evidence.");
    return evidence;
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

static FrenchNoteMeaning15Evidence ReadBoundNoteMeanings(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid note classification evidence.");
    var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    foreach (var field in document.RootElement.EnumerateObject())
        if (field.Name is not ("inputSha256" or "meanings") || !fields.TryAdd(field.Name, field.Value))
            throw new InvalidDataException("Invalid or duplicate note evidence field.");
    if (!fields.TryGetValue("inputSha256", out var hashField) || hashField.ValueKind != JsonValueKind.String ||
        hashField.GetString() is not string hash || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
        !fields.TryGetValue("meanings", out var values) || values.ValueKind != JsonValueKind.Object)
        throw new InvalidDataException("Invalid note evidence identity or classifications.");
    var meanings = new Dictionary<int, FrenchNoteMeaning>();
    foreach (var field in values.EnumerateObject())
        if (meanings.Count >= 10_000 || !int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            index < 0 || field.Name != index.ToString(CultureInfo.InvariantCulture) || field.Value.ValueKind != JsonValueKind.String ||
            !Enum.TryParse<FrenchNoteMeaning>(field.Value.GetString(), false, out var meaning) ||
            !string.Equals(Enum.GetName(meaning), field.Value.GetString(), StringComparison.Ordinal) || !meanings.TryAdd(index, meaning))
            throw new InvalidDataException("Invalid or duplicate note classification.");
    return new(hash, meanings);
}

static (string Hash, IReadOnlyDictionary<int, string> Formats, IReadOnlyDictionary<int, int> Years) ReadCardDateEvidence(string path)
{
    using var document = JsonDocument.Parse(ReadInput(path, 1_000_000), new JsonDocumentOptions { MaxDepth = 4 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid card-date evidence.");
    var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    foreach (var field in document.RootElement.EnumerateObject())
        if (field.Name is not ("inputSha256" or "formats" or "years") || !fields.TryAdd(field.Name, field.Value))
            throw new InvalidDataException("Invalid or duplicate card-date evidence field.");
    if (!fields.TryGetValue("inputSha256", out var hashElement) || hashElement.ValueKind != JsonValueKind.String ||
        hashElement.GetString() is not string hash || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) ||
        !fields.TryGetValue("formats", out var formatElement) || formatElement.ValueKind != JsonValueKind.Object)
        throw new InvalidDataException("Invalid card-date evidence identity or formats.");
    var formats = new Dictionary<int, string>();
    var years = new Dictionary<int, int>();
    int Index(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index >= 0 &&
        value == index.ToString(CultureInfo.InvariantCulture) ? index : throw new InvalidDataException("Invalid card-date index.");
    foreach (var field in formatElement.EnumerateObject())
        if (formats.Count >= 10_000 || field.Value.ValueKind != JsonValueKind.String || field.Value.GetString() is not string format ||
            format.Length is 0 or > 16 || !formats.TryAdd(Index(field.Name), format))
            throw new InvalidDataException("Invalid card-date format.");
    if (formats.Count == 0) throw new InvalidDataException("Card-date formats are required.");
    if (fields.TryGetValue("years", out var yearElement))
    {
        if (yearElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid card-date years.");
        foreach (var field in yearElement.EnumerateObject())
        {
            var index = Index(field.Name);
            if (years.Count >= 10_000 || !formats.ContainsKey(index) || field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out var year) || !years.TryAdd(index, year))
                throw new InvalidDataException("Invalid card-date year.");
        }
    }
    return (hash, formats, years);
}

static FrenchChorusDirectoryEvidence ReadChorusDirectoryEvidence(string path)
{
    var bytes = ReadInput(path);
    if (bytes.Length > 100_000) throw new InvalidDataException("Chorus directory evidence exceeds its size limit.");
    using var document = JsonDocument.Parse(bytes);
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Chorus directory evidence.");
    var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
    foreach (var field in document.RootElement.EnumerateObject())
        if (!new[] { "buyerSiret", "requiresServiceCode", "requiresPurchaseOrder", "requiresEither", "allowedServiceCodes", "buyerIsPublic", "agentSiretActivity", "sellerSiretPrivacy", "accountIsIban", "sellerIdentifierRegistryMatches", "sellerSiretActivity", "sellerIdentifierPrivacy", "bicCountryCodes", "bicDirectoryMembership", "sellerVatIdentifierSelection" }.Contains(field.Name, StringComparer.Ordinal) || !fields.TryAdd(field.Name, field.Value))
            throw new InvalidDataException("Invalid or duplicate Chorus directory field.");
    if (!new[] { "buyerSiret", "requiresServiceCode", "requiresPurchaseOrder", "requiresEither", "allowedServiceCodes" }.All(fields.ContainsKey) || fields["buyerSiret"].ValueKind != JsonValueKind.String ||
        fields["requiresServiceCode"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
        fields["requiresPurchaseOrder"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
        fields["requiresEither"].ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
        fields["allowedServiceCodes"].ValueKind != JsonValueKind.Array)
        throw new InvalidDataException("Invalid Chorus directory evidence fields.");
    var siret = fields["buyerSiret"].GetString()!;
    if (siret.Length != 14 || siret.Any(c => c is < '0' or > '9')) throw new InvalidDataException("Invalid buyer SIRET.");
    var codes = new HashSet<string>(StringComparer.Ordinal);
    foreach (var value in fields["allowedServiceCodes"].EnumerateArray())
    {
        if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Invalid Chorus service code.");
        var code = value.GetString();
        if (code is null || code.Length is 0 or > 100 || codes.Count >= 10000 || !codes.Add(code))
            throw new InvalidDataException("Invalid or duplicate Chorus service code.");
    }
    bool? buyerIsPublic = null;
    if (fields.TryGetValue("buyerIsPublic", out var publicValue))
    {
        if (publicValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new InvalidDataException("Invalid buyer public-status evidence.");
        buyerIsPublic = publicValue.GetBoolean();
    }
    Dictionary<string, bool>? ReadSiretFlags(string name)
    {
        if (!fields.TryGetValue(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid SIRET evidence.");
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateObject())
        {
            if (item.Name.Length != 14 || item.Name.Any(c => c is < '0' or > '9') || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                result.Count >= 10000 || !result.TryAdd(item.Name, item.Value.GetBoolean()))
                throw new InvalidDataException("Invalid or duplicate SIRET evidence.");
        }
        return result;
    }
    Dictionary<string, bool>? accountIsIban = null;
    if (fields.TryGetValue("accountIsIban", out var accounts))
    {
        if (accounts.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid payment account evidence.");
        accountIsIban = new(StringComparer.Ordinal);
        foreach (var account in accounts.EnumerateObject())
            if (string.IsNullOrWhiteSpace(account.Name) || account.Name.Length > 255 || account.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                accountIsIban.Count >= 10000 || !accountIsIban.TryAdd(account.Name, account.Value.GetBoolean()))
                throw new InvalidDataException("Invalid or duplicate payment account evidence.");
    }
    Dictionary<string, bool>? sellerIdentifierMatches = null;
    if (fields.TryGetValue("sellerIdentifierRegistryMatches", out var identifierMatches))
    {
        if (identifierMatches.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid seller identifier evidence.");
        sellerIdentifierMatches = new(StringComparer.Ordinal);
        foreach (var item in identifierMatches.EnumerateObject())
            if (item.Name.Length is < 6 or > 100 || item.Name[4] != ':' || item.Name[..4] is not ("0226" or "0227" or "0228" or "0229") ||
                item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || sellerIdentifierMatches.Count >= 10000 ||
                !sellerIdentifierMatches.TryAdd(item.Name, item.Value.GetBoolean()))
                throw new InvalidDataException("Invalid or duplicate seller identifier evidence.");
    }
    Dictionary<string, bool>? ReadFlags(string name)
    {
        if (!fields.TryGetValue(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Chorus evidence.");
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateObject())
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 255 || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || result.Count >= 10000 || !result.TryAdd(item.Name, item.Value.GetBoolean()))
                throw new InvalidDataException("Invalid or duplicate Chorus evidence.");
        return result;
    }
    Dictionary<string, string>? vatSelections = null;
    if (fields.TryGetValue("sellerVatIdentifierSelection", out var selections))
    {
        if (selections.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid seller VAT selection.");
        vatSelections = new(StringComparer.Ordinal);
        foreach (var item in selections.EnumerateObject())
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 255 || item.Value.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(item.Value.GetString()) || item.Value.GetString()!.Length > 255 || vatSelections.Count >= 10000 || !vatSelections.TryAdd(item.Name, item.Value.GetString()!))
                throw new InvalidDataException("Invalid or duplicate seller VAT selection.");
    }
    HashSet<string>? bicCountries = null;
    if (fields.TryGetValue("bicCountryCodes", out var countries))
    {
        if (countries.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid BIC country codes.");
        bicCountries = new(StringComparer.Ordinal);
        foreach (var item in countries.EnumerateArray())
        {
            var code = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (code is null || code.Length != 2 || code.Any(c => c is < 'A' or > 'Z') || bicCountries.Count >= 1000 || !bicCountries.Add(code))
                throw new InvalidDataException("Invalid or duplicate BIC country code.");
        }
    }
    return new FrenchChorusDirectoryEvidence(siret, fields["requiresServiceCode"].GetBoolean(), fields["requiresPurchaseOrder"].GetBoolean(), fields["requiresEither"].GetBoolean(), codes)
    {
        BuyerIsPublic = buyerIsPublic,
        AgentSiretActivity = ReadSiretFlags("agentSiretActivity"),
        SellerSiretPrivacy = ReadSiretFlags("sellerSiretPrivacy"),
        SellerSiretActivity = ReadSiretFlags("sellerSiretActivity"),
        SellerIdentifierPrivacy = ReadFlags("sellerIdentifierPrivacy"),
        BicCountryCodes = bicCountries,
        BicDirectoryMembership = ReadFlags("bicDirectoryMembership"),
        SellerVatIdentifierSelection = vatSelections,
        AccountIsIban = accountIsIban,
        SellerIdentifierRegistryMatches = sellerIdentifierMatches
    };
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

static T ReadLinePriceEvidence<T>(string path) where T : class
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
    void CheckDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject())
            {
                if (!names.Add(item.Name)) throw new InvalidDataException("Duplicate line price evidence field.");
                CheckDuplicates(item.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckDuplicates(item);
    }
    CheckDuplicates(document.RootElement);
    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 12 };
    return JsonSerializer.Deserialize<T>(bytes, options) ?? throw new InvalidDataException("Missing line price evidence.");
}

static T ReadFrenchExternalEvidence<T>(string path) where T : class
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
    void Check(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate external evidence property.");
                Check(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Check(item);
    }
    Check(document.RootElement);
    if (document.RootElement.ValueKind != JsonValueKind.Object ||
        !document.RootElement.TryGetProperty("inputSha256", out var identity) || identity.ValueKind != JsonValueKind.String ||
        identity.GetString() is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigit))
        throw new InvalidDataException("External evidence requires a SHA-256 identity.");
    if (document.RootElement.TryGetProperty("byGroup", out var groups))
    {
        if (groups.ValueKind != JsonValueKind.Object) throw new InvalidDataException("External evidence groups must be an object.");
        var count = 0;
        foreach (var group in groups.EnumerateObject())
            if (++count > 10000 || !int.TryParse(group.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                index < 0 || group.Name != index.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("Invalid external evidence group position.");
    }
    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 12 };
    return JsonSerializer.Deserialize<T>(bytes, options) ?? throw new InvalidDataException("Missing external evidence.");
}

static IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine> ReadVatInclusiveLines(string path)
{
    var bytes = ReadInput(path, 1_000_000);
    using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
    if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("VAT-inclusive line evidence must be an object.");
    static FrenchInvoice15UblInclusiveAmounts ReadUblAmounts(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("UBL inclusive amounts must be an object.");
        string? hash = null, currency = null, lineAmount = null, unitPrice = null;
        List<string>? adjustments = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in element.EnumerateObject())
        {
            if (!seen.Add(field.Name)) throw new InvalidDataException("Duplicate UBL inclusive amount field.");
            if (field.NameEquals("adjustmentAmounts"))
            {
                if (field.Value.ValueKind == JsonValueKind.Null) continue;
                if (field.Value.ValueKind != JsonValueKind.Array) throw new InvalidDataException("UBL inclusive adjustments must be an array.");
                adjustments = [];
                foreach (var item in field.Value.EnumerateArray())
                {
                    var value = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                    if (adjustments.Count >= 10_000 || value is null || value.Length is 0 or > 32)
                        throw new InvalidDataException("Invalid UBL inclusive adjustment amount.");
                    adjustments.Add(value);
                }
                continue;
            }
            if (field.Value.ValueKind == JsonValueKind.Null && field.Name is ("lineAmount" or "unitPrice")) continue;
            var text = field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString() : null;
            if (text is null || text.Length is 0 or > 128)
                throw new InvalidDataException("Invalid UBL inclusive amount field.");
            if (field.NameEquals("inputSha256")) hash = text;
            else if (field.NameEquals("currencyCode")) currency = text;
            else if (field.NameEquals("lineAmount")) lineAmount = text;
            else if (field.NameEquals("unitPrice")) unitPrice = text;
            else throw new InvalidDataException("Unknown UBL inclusive amount field.");
        }
        if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit) || currency is null ||
            currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z'))
            throw new InvalidDataException("UBL inclusive amounts require an input hash and currency code.");
        return new(hash, currency, lineAmount, unitPrice, adjustments);
    }
    var result = new Dictionary<string, FrenchInvoice15VatInclusiveLine>(StringComparer.Ordinal);
    foreach (var entry in document.RootElement.EnumerateObject())
    {
        if (result.Count >= 10_000 || string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 1024 || entry.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid VAT-inclusive line evidence.");
        bool? method = null, vatCharged = null;
        FrenchInvoice15UblInclusiveAmounts? ublAmounts = null;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in entry.Value.EnumerateObject())
        {
            if (!fields.Add(field.Name)) throw new InvalidDataException("Duplicate VAT-inclusive line evidence field.");
            if (field.NameEquals("usesVatInclusiveMethod") && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) method = field.Value.GetBoolean();
            else if (field.NameEquals("vatCharged") && field.Value.ValueKind is (JsonValueKind.True or JsonValueKind.False)) vatCharged = field.Value.GetBoolean();
            else if (field.NameEquals("ublAmounts") && field.Value.ValueKind == JsonValueKind.Object) ublAmounts = ReadUblAmounts(field.Value);
            else if (!field.NameEquals("vatCharged") || field.Value.ValueKind != JsonValueKind.Null) throw new InvalidDataException("Invalid VAT-inclusive line evidence field.");
        }
        if (method is null || !result.TryAdd(entry.Name, new(method.Value, vatCharged) { UblAmounts = ublAmounts }))
            throw new InvalidDataException("Missing method or duplicate VAT-inclusive line evidence.");
    }
    return result;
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
        "hasPaymentDueDate", "deliveryDateKnownAndDifferent", "hasDeliveryDateOrPeriod", "lineSellers", "isServiceSupply", "sellerOptedVatOnDebits", "deliveryLineId", "depositPaymentDate", "depositPaymentEvidence", "paidPaymentEvidence", "deliveryAddresses", "deliveryDates", "singleTaxableEntityAssociation");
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
    List<FrenchDeliveryAddress15Evidence>? addresses = null;
    if (fields.TryGetValue("deliveryAddresses", out var addressesJson))
    {
        if (addressesJson.ValueKind != JsonValueKind.Array || addressesJson.GetArrayLength() > 10000)
            throw new InvalidDataException("Invalid delivery address evidence.");
        addresses = [];
        foreach (var item in addressesJson.EnumerateArray())
        {
            var address = Fields(item, "inputSha256", "lineId", "occurrence", "addressDiffers", "requiresOwnAddress");
            if (!address.TryGetValue("occurrence", out var occurrence) || occurrence.ValueKind != JsonValueKind.Number || !occurrence.TryGetInt32(out var index))
                throw new InvalidDataException("Invalid delivery address occurrence.");
            addresses.Add(new(OptionalString(address, "inputSha256") ?? "", OptionalString(address, "lineId"), index, OptionalBool(address, "addressDiffers")) { RequiresOwnAddress = OptionalBool(address, "requiresOwnAddress") });
        }
    }
    FrenchDeliveryDates15Evidence? deliveryDates = null;
    if (fields.TryGetValue("deliveryDates", out var deliveryDatesJson))
    {
        var dateFields = Fields(deliveryDatesJson, "inputSha256", "allDeliveriesProvided", "deliveries", "isPeriodicInvoice", "periodStart", "periodEnd");
        static DateOnly? OptionalDate(Dictionary<string, JsonElement> values, string name)
        {
            var text = OptionalString(values, name);
            if (text is null) return null;
            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                throw new InvalidDataException("Invalid delivery evidence date.");
            return value;
        }
        if (!dateFields.TryGetValue("deliveries", out var deliveriesJson) || deliveriesJson.ValueKind != JsonValueKind.Array || deliveriesJson.GetArrayLength() > 10000)
            throw new InvalidDataException("Invalid delivery date evidence.");
        var deliveryFacts = new List<FrenchActualDelivery15>();
        foreach (var item in deliveriesJson.EnumerateArray())
        {
            var fact = Fields(item, "lineId", "date");
            deliveryFacts.Add(new(OptionalString(fact, "lineId"), OptionalDate(fact, "date") ?? throw new InvalidDataException("Missing delivery date.")));
        }
        deliveryDates = new(OptionalString(dateFields, "inputSha256") ?? "", RequiredBool(dateFields, "allDeliveriesProvided"), deliveryFacts)
        { IsPeriodicInvoice = OptionalBool(dateFields, "isPeriodicInvoice"), PeriodStart = OptionalDate(dateFields, "periodStart"), PeriodEnd = OptionalDate(dateFields, "periodEnd") };
    }
    FrenchDepositPayment15Evidence? depositEvidence = null;
    if (fields.TryGetValue("depositPaymentEvidence", out var depositJson))
    {
        var deposit = Fields(depositJson, "inputSha256", "isDetermined", "paymentDate");
        var dateText = OptionalString(deposit, "paymentDate");
        DateOnly? paymentDate = null;
        if (dateText is not null)
        {
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate))
                throw new InvalidDataException("Invalid deposit payment evidence date.");
            paymentDate = parsedPaymentDate;
        }
        depositEvidence = new(OptionalString(deposit, "inputSha256") ?? "", OptionalBool(deposit, "isDetermined"), paymentDate);
    }
    FrenchPaidPayment15Evidence? paidEvidence = null;
    if (fields.TryGetValue("paidPaymentEvidence", out var paidJson))
    {
        var paid = Fields(paidJson, "inputSha256", "paymentDate");
        var dateText = OptionalString(paid, "paymentDate");
        DateOnly? paymentDate = null;
        if (dateText is not null)
        {
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaidDate))
                throw new InvalidDataException("Invalid paid invoice evidence date.");
            paymentDate = parsedPaidDate;
        }
        paidEvidence = new(OptionalString(paid, "inputSha256") ?? "", paymentDate);
    }
    FrenchSingleTaxableEntity15Association? entityAssociation = null;
    if (fields.TryGetValue("singleTaxableEntityAssociation", out var associationJson))
    {
        var association = Fields(associationJson, "inputSha256", "entitySiren", "representativeVatId", "representsEntity");
        entityAssociation = new(OptionalString(association, "inputSha256") ?? "", OptionalString(association, "entitySiren") ?? "",
            OptionalString(association, "representativeVatId") ?? "", OptionalBool(association, "representsEntity"));
    }
    var hasPaymentDate = OptionalBool(fields, "hasPaymentDueDate") ?? FrenchInvoiceContext15.HasPaymentDueDate(invoice)
        ?? throw new InvalidDataException("The invoice payment date presence could not be established.");
    var hasDeliveryDate = OptionalBool(fields, "hasDeliveryDateOrPeriod") ?? FrenchInvoiceContext15.HasDeliveryDateOrPeriod(invoice)
        ?? throw new InvalidDataException("The invoice delivery date presence could not be established.");
    var depositDateText = OptionalString(fields, "depositPaymentDate");
    DateOnly? depositDate = null;
    if (depositDateText is not null)
    {
        if (!DateOnly.TryParseExact(depositDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDepositDate))
            throw new InvalidDataException("Invalid advance-payment date.");
        depositDate = parsedDepositDate;
    }
    return new(date, OptionalString(fields, "invoiceType"), OptionalBool(fields, "isGoodsSupply"), OptionalBool(fields, "deliveryAddressDiffers"),
        OptionalString(fields, "deliveryAddressLine1"), OptionalString(fields, "deliveryCity"), OptionalString(fields, "deliveryPostalCode"),
        OptionalString(fields, "deliveryCountry"), OptionalBool(fields, "depositDateKnownAndDifferent"), hasPaymentDate,
        OptionalBool(fields, "deliveryDateKnownAndDifferent"), hasDeliveryDate, lines)
    {
        IsServiceSupply = OptionalBool(fields, "isServiceSupply"),
        SellerOptedVatOnDebits = OptionalBool(fields, "sellerOptedVatOnDebits"),
        DeliveryLineId = OptionalString(fields, "deliveryLineId"),
        DepositPaymentDate = depositDate,
        DepositPaymentEvidence = depositEvidence,
        PaidPaymentEvidence = paidEvidence,
        DeliveryAddresses = addresses,
        DeliveryDates = deliveryDates,
        SingleTaxableEntityAssociation = entityAssociation
    };
}

static async Task WriteOutputAsync(string path, byte[] content, bool privateFile = false, bool overwrite = true)
{
    var destination = Path.GetFullPath(path);
    var directory = Path.GetDirectoryName(destination)!;
    var temporary = Path.Combine(directory, ".einvoice-" + Guid.NewGuid().ToString("N") + ".tmp");
    try
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            BufferSize = 65536, Options = FileOptions.Asynchronous | FileOptions.WriteThrough };
        if (privateFile && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using (var stream = new FileStream(temporary, options))
        {
            await stream.WriteAsync(content);
            await stream.FlushAsync();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite);
    }
    finally { if (File.Exists(temporary)) File.Delete(temporary); }
}

static string SafeText(string? value) => new((value ?? "-").Select(c => char.IsControl(c) ? ' ' : c).ToArray());
static string? ValidationWorker()
{
    var configured = Environment.GetEnvironmentVariable("EINVOICE_VALIDATION_WORKER");
    if (configured is not null) return configured;
    var name = OperatingSystem.IsWindows() ? "EInvoice.Validation.Worker.exe" : "EInvoice.Validation.Worker";
    var bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "worker", name));
    return File.Exists(bundled) ? bundled : null;
}
static bool ConfiguredFile(string name)
{
    var path = Environment.GetEnvironmentVariable(name);
    return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
}
static bool ConfiguredDirectory(string name)
{
    var path = Environment.GetEnvironmentVariable(name);
    return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path);
}
static bool ConfiguredAbsolutePath(string name)
{
    var path = Environment.GetEnvironmentVariable(name);
    return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
}
static (string? PublicKey, string? Signature) IssuanceTrust(string packageRoot)
{
    var publicKeyPath = Environment.GetEnvironmentVariable("EINVOICE_RULE_PUBLIC_KEY_PATH");
    var signaturePath = Environment.GetEnvironmentVariable("EINVOICE_RULE_SIGNATURE_PATH");
    if (publicKeyPath is null && signaturePath is null) return (null, null);
    if (string.IsNullOrWhiteSpace(publicKeyPath) || string.IsNullOrWhiteSpace(signaturePath) ||
        !Path.IsPathFullyQualified(publicKeyPath) || !Path.IsPathFullyQualified(signaturePath))
        throw new InvalidDataException("Both absolute rule public key and signature paths are required.");
    var relative = Path.GetRelativePath(Path.GetFullPath(packageRoot), Path.GetFullPath(publicKeyPath));
    if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        throw new InvalidDataException("The rule trust key must be outside the package directory.");
    var pem = new System.Text.UTF8Encoding(false, true).GetString(SignedRuleTrust.ReadProtectedFile(publicKeyPath, 16384));
    if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new InvalidDataException("Expected a public key PEM.");
    using var key = RSA.Create();
    key.ImportFromPem(pem);
    if (key.KeySize < 2048) throw new InvalidDataException("The rule trust key is too small.");
    var proof = SignedRuleTrust.ReadProtectedFile(signaturePath, 8192);
    return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(proof));
}
static LoadedRulePackage LoadOfflinePackage(string packageRoot)
{
    var trust = IssuanceTrust(packageRoot);
    if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
        throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
    return trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(packageRoot) :
        new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(packageRoot);
}
static (SharedIssuanceContext Context, ActiveRuleSnapshot? Active) CliSharedCapture(string packageRoot, string version)
{
    var trust = IssuanceTrust(packageRoot);
    var key = trust.PublicKey is null ? null : Convert.FromBase64String(trust.PublicKey);
    return CliSharedRules.Capture(packageRoot, version, key, trust.Signature is null ? null : Convert.FromBase64String(trust.Signature));
}
static SharedIssuanceContext CliSharedContext(string packageRoot, string version) => CliSharedCapture(packageRoot, version).Context;
static HybridInvoicePresentation CliPresentation(string[] args)
{
    string? culture = null, design = null;
    foreach (var option in args.Skip(11))
    {
        if (option.StartsWith("--culture=", StringComparison.Ordinal) && culture is null) culture = option[10..];
        else if (option.StartsWith("--design=", StringComparison.Ordinal) && design is null) design = option[9..];
        else throw new ArgumentException("Unknown or duplicate presentation option.");
    }
    return HybridInvoicePresentation.Resolve(culture, design);
}
static IsolatedValidator IssuanceValidator(string worker, string packageRoot, SharedIssuanceContext? context = null, XmlInputLimits? inputLimits = null)
{
    var trust = IssuanceTrust(packageRoot);
    if (context is not null)
    {
        var keyHash = trust.PublicKey is null ? "unsigned" : Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(trust.PublicKey))).ToLowerInvariant();
        if (context.TrustKeySha256 != keyHash) throw new InvalidOperationException("Shared rule trust changed.");
    }
    return new IsolatedValidator(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
    { RuleTrustPublicKey = trust.PublicKey, RuleTrustSignature = trust.Signature,
      ExpectedManifestSha256 = context?.ManifestSha256, ExpectedEngineIdentity = context?.EngineIdentity, InputLimits = inputLimits ?? new XmlInputLimits() });
}
static async Task<Result> CliValidateIssuanceAsync(string worker, string packageRoot, string version, byte[] xml,
    SharedIssuanceContext? context, CancellationToken token = default, XmlInputLimits? inputLimits = null)
{
    if (context is not null && context.ActivationAuthorizationSha256.Length != 0)
    {
        var captured = CliSharedCapture(packageRoot, version);
        if (captured.Context != context || captured.Active is null) throw new InvalidOperationException("Shared activation changed.");
        var pinned = captured.Active.CreateIsolated(new ValidationWorkerOptions(worker, [], TimeSpan.FromSeconds(30), 1_000_000_000, 512_000_000)
        { ExpectedManifestSha256 = context.ManifestSha256, ExpectedEngineIdentity = context.EngineIdentity, InputLimits = inputLimits ?? new XmlInputLimits() });
        return await pinned.ValidateAsync(xml, token);
    }
    return await IssuanceValidator(worker, packageRoot, context, inputLimits).ValidateAsync(xml, Path.GetFullPath(packageRoot), version, token);
}
static string Outcome(Result result) => result.Outcome;
static int ValidationExit(Result result) => result.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };

if (args.Length > 0 && args[0] == CliIsolation.WorkerFlag)
{
    if (Environment.GetEnvironmentVariable("EINVOICE_CLI_WORKER") != "1") return 64;
    args = args[1..];
}
else if (CliIsolation.Applies(args))
    return await CliIsolation.RunAsync(args);

try
{
    if (args.Length > 0 && (args[0] is "italy" or "hungary" or "romania" or "spain" or "switzerland" or "austria" || NationalOptions.IsRegional(args[0]))) return await NationalCommand.Run(args, ReadInput, LoadOfflinePackage);
    if (args.Length > 0 && args[0] == "poland") return await PolandCommand.Run(args, ReadInput);
    if (args.Length > 0 && args[0] == "offline") args = CliOffline.Resolve(args, LoadOfflinePackage);
    if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
        return Usage(0);
    if (args.Length >= 2 && (args[0] is "setup" or "update" or "rollback" ||
        (args[0] is "doctor" or "validate" && File.Exists(Path.Combine(args[1], "rules.lock.json")))))
    {
        if (CliSharedRules.ActivationConfigured())
            throw new InvalidDataException("Use signed activation commands for managed installations.");
        var cache = new RuleCache(args[1], LoadOfflinePackage);
        try
        {
            if (args.Length >= 5 && args[0] is "setup" or "update")
                Console.WriteLine(JsonSerializer.Serialize(await cache.InstallAsync(args[2], args[3], args[4..], args[0] == "update")));
            else if (args.Length == 2 && args[0] == "rollback")
                Console.WriteLine(JsonSerializer.Serialize(cache.Rollback()));
            else if (args.Length == 2 && args[0] == "doctor")
                Console.WriteLine(JsonSerializer.Serialize(cache.Current().Select(x => new
                {
                    x.Package.Standard, x.Package.Version, x.Package.ManifestSha256,
                    profiles = new EInvoiceSdk(x.Package.Registry).AvailableProfileRegistrations
                })));
            else if (args[0] == "validate" && (args.Length == 3 || (args.Length == 4 && args[3].StartsWith("--version=", StringComparison.Ordinal))))
            {
                var bytes = ReadInput(args[2]);
                var package = cache.Resolve(bytes, args.Length == 4 ? args[3][10..] : null).Package;
                var result = new EInvoiceSdk(package.Registry).Validate(bytes, package.Version);
                Console.WriteLine(JsonSerializer.Serialize(new { package.Version, package.ManifestSha256,
                    outcome = result.Outcome, result.Issues, guidance = DiagnosticGuidance.Report(result, "en") }));
                return ValidationExit(result);
            }
            else return Usage();
            return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name,
                reason = ex is InvalidDataException ? ex.Message : "Check the pinned bundle, installation directory and licensed assets." }));
            return 3;
        }
    }
    if (args.Length == 4 && args[0] == "provision-offline")
    {
        var installed = OfflineAssetInstaller.Install(args[1], args[2], args[3]);
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "installed", destination = installed.Destination, fileCount = installed.FileCount, rulePackages = installed.RulePackages }));
        return 0;
    }
    if (args.Length == 2 && args[0] == "doctor")
    {
        var trust = IssuanceTrust(args[1]);
        if (CliSharedRules.ActivationConfigured() && trust.PublicKey is null)
            throw new InvalidOperationException("Activated rule discovery requires signed rule trust.");
        var package = trust.PublicKey is null ? PortableRulePackage.LoadWithIdentity(args[1]) :
            new SignedRuleTrust(Convert.FromBase64String(trust.PublicKey), Convert.FromBase64String(trust.Signature!)).LoadWithIdentity(args[1]);
        var sdk = new EInvoiceSdk(package.Registry);
        var activated = CliSharedRules.ActivationConfigured();
        var active = activated ? CliSharedCapture(args[1], package.Version).Active ??
            throw new InvalidOperationException("The active rule authorization is unavailable.") : null;
        var profiles = active is null ? sdk.AvailableProfileRegistrations :
            new[] { new ProfileRuleRegistration(active.Authorization.Profile, active.Authorization.Version, false) };
        var worker = ValidationWorker();
        var capabilities = sdk.GetCapabilities();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            jsonContractVersions = capabilities.JsonContractVersions,
            xmlSyntaxes = capabilities.InvoiceSyntaxes,
            inputFormats = capabilities.InputFormats.Append("edifact"),
            outputFormats = capabilities.OutputFormats.Append("edifact"),
            profiles = profiles.Select(p => new { syntax = p.Identity.Syntax.ToString(), specificationId = p.Identity.SpecificationId,
                processId = p.Identity.ProcessId, version = p.Version, ignoreProcessId = p.IgnoreProcessId }),
            profileSnapshot = active is null ? "startup" : "authorized-active",
            ruleManifestSha256 = active?.Authorization.ManifestSha256,
            ruleActivationSequence = active?.Authorization.Sequence,
            validationWorkerConfigured = !string.IsNullOrWhiteSpace(worker) && Path.IsPathFullyQualified(worker) && File.Exists(worker),
            signedRuleTrustConfigured = trust.PublicKey is not null,
            activationAuthorized = activated,
            hybridIssuanceRequiresCallerAssets = true,
            existingPdfConversionRequiresCallerTools = true,
            existingPdfEmbeddingRequiresCallerTools = true,
            pdfA3Levels = capabilities.PdfA3Levels,
            hybridJurisdictions = capabilities.HybridJurisdictions,
            hybridHtmlRenderingConfigured = ConfiguredAbsolutePath("EINVOICE_QPDF_PATH") &&
                ConfiguredAbsolutePath("EINVOICE_VERAPDF_PATH") && ConfiguredAbsolutePath("EINVOICE_HYBRID_WORK_PATH"),
            pdfTools = new
            {
                qpdf = ConfiguredFile("EINVOICE_QPDF_PATH"),
                veraPdf = ConfiguredFile("EINVOICE_VERAPDF_PATH"),
                ghostscript = ConfiguredFile("EINVOICE_GHOSTSCRIPT_PATH"),
                pdfText = ConfiguredFile("EINVOICE_PDFTOTEXT_PATH"),
                icc = ConfiguredFile("EINVOICE_HYBRID_ICC_PATH"),
                font = ConfiguredFile("EINVOICE_HYBRID_FONT_PATH"),
                workDirectory = ConfiguredDirectory("EINVOICE_HYBRID_WORK_PATH")
            },
            probesExecuted = false,
            batchXmlIssuance = true,
            sharedIdempotencyAvailable = true,
            offlineAssetProvisioning = true,
            offlineRuntimeProfiles = true,
            htmlRendering = true,
            supervisedErpCommands = true,
            transport = Array.Empty<string>()
        }));
        return 0;
    }
    if (args.Length is >= 4 and <= 7 && args[0] == "render-html")
    {
        if (args[1] is not ("xml" or "pdf") || args[1] == "xml" && args.Length > 5)
            throw new ArgumentException("Select xml or pdf and applicable rendering options.");
        var culture = args.Length >= 5 ? CultureInfo.GetCultureInfo(args[4]) : CultureInfo.InvariantCulture;
        var input = args[2] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[2]);
        InvoiceHtmlResult rendered;
        if (args[1] == "xml") rendered = InvoiceHtmlRenderer.RenderXml(input, culture);
        else
        {
            var qpdf = Environment.GetEnvironmentVariable("EINVOICE_QPDF_PATH");
            var vera = Environment.GetEnvironmentVariable("EINVOICE_VERAPDF_PATH");
            var work = Environment.GetEnvironmentVariable("EINVOICE_HYBRID_WORK_PATH");
            if (string.IsNullOrWhiteSpace(qpdf) || string.IsNullOrWhiteSpace(vera) || string.IsNullOrWhiteSpace(work) ||
                !Path.IsPathFullyQualified(qpdf) || !Path.IsPathFullyQualified(vera) || !Path.IsPathFullyQualified(work))
                throw new ArgumentException("Hybrid rendering requires absolute qpdf, veraPDF and work-directory paths.");
            var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 6 ? args[5] : null, args.Length >= 7 ? args[6] : null);
            var reader = new HybridInvoiceReader(new QpdfHybridBackend(qpdf, Path.Combine(work, "qpdf")),
                new VeraPdfValidator(vera, Path.Combine(work, "verapdf"), level: selection.Level), null, selection.Jurisdiction);
            rendered = InvoiceHtmlRenderer.RenderHybrid(input, reader, culture);
        }
        if (!rendered.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", rendered.Issues }));
            return 3;
        }
        var html = System.Text.Encoding.UTF8.GetBytes(rendered.Html!);
        if (args[3] == "-") await Console.OpenStandardOutput().WriteAsync(html);
        else await WriteOutputAsync(args[3], html, privateFile: true);
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "rendered", rendered.Omissions }));
        return 0;
    }
    if (args.Length is >= 7 and <= 9 && args[0] == "compare-pdf")
    {
        if (args.Skip(3).Take(4).Any(path => !Path.IsPathFullyQualified(path))) throw new ArgumentException("Tool and work paths must be absolute.");
        var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 8 ? args[7] : null, args.Length >= 9 ? args[8] : null);
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(args[3], Path.Combine(args[6], "qpdf")),
            new VeraPdfValidator(args[4], Path.Combine(args[6], "verapdf"), level: selection.Level), null, selection.Jurisdiction);
        var extractor = new PdftotextInvoiceExtractor(args[5], Path.Combine(args[6], "pdf-text"), CultureInfo.GetCultureInfo(args[2]));
        var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
        var comparison = new HybridInvoiceComparer(reader, extractor).Compare(input);
        Console.WriteLine(JsonSerializer.Serialize(comparison));
        return comparison.HasDifferences ? 2 : comparison.HasInconclusiveFields || comparison.Fields.Count == 0 ? 3 : 0;
    }
    if (args.Length is >= 6 and <= 8 && args[0] == "extract-pdf")
    {
        if (!Path.IsPathFullyQualified(args[3]) || !Path.IsPathFullyQualified(args[4]) || !Path.IsPathFullyQualified(args[5]))
            throw new ArgumentException("Tool and work paths must be absolute.");
        var selection = HybridInvoiceReadOptions.Resolve(args.Length >= 7 ? args[6] : null, args.Length >= 8 ? args[7] : null);
        var input = args[1] == "-" ? await ReadStandardInputAsync(40_000_000) : ReadInput(args[1]);
        var reader = new HybridInvoiceReader(new QpdfHybridBackend(args[3], Path.Combine(args[5], "qpdf")),
            new VeraPdfValidator(args[4], Path.Combine(args[5], "verapdf"), level: selection.Level), null, selection.Jurisdiction);
        var extracted = reader.Read(input);
        if (!extracted.Succeeded)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", extracted.Issues, extracted.PdfA }));
            return 3;
        }
        if (args[2] == "-") await Console.OpenStandardOutput().WriteAsync(extracted.Xml!);
        else await WriteOutputAsync(args[2], extracted.Xml!);
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "valid" }));
        return 0;
    }
    if ((args.Length == 5 || args.Length == 6 && args[5] == "--large-input") && args[0] == "issue-xml-batch")
    {
        var large = args.Length == 6;
        var inputLimit = large ? XmlInputLimits.HardMaxBytes : 40_000_000;
        var batch = args[3] == "-" ? await ReadStandardInputAsync(inputLimit) : ReadInput(args[3], inputLimit);
        var inputLimits = large ? FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits : new XmlInputLimits();
        var batchLimits = large ? new BatchValidationOptions { MaximumDocumentBytes = inputLimit, MaximumJsonDocumentBytes = inputLimit,
            MaximumBatchJsonBytes = inputLimit, MaximumBatchXmlBytes = inputLimit, InvoiceProcessingLimits = new InvoiceReadLimits(inputLimit, inputLimit, inputLimit, inputLimit) }
            : new BatchValidationOptions();
        var maximumStoredContent = FileIssuanceIdempotency.DefaultMaximumContentBytes;
        var storeSetting = Environment.GetEnvironmentVariable("EINVOICE_MAX_IDEMPOTENCY_CONTENT_BYTES");
        if (storeSetting is not null && (!large || !int.TryParse(storeSetting, out maximumStoredContent) || maximumStoredContent is < 1 or > FileIssuanceIdempotency.HardMaximumContentBytes))
            throw new ArgumentException("Invalid idempotency content limit or large batch setting.");
        var shared = CliIdempotency.SharedEnabled();
        var activated = CliSharedRules.ActivationConfigured();
        if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
            throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
        var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
        var fingerprint = shared ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml-batch",
            large ? ["large-input:100000000:100000000"] : [], batch) : CliIdempotency.Fingerprint(args, 4, batch);
        var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
        {
            var worker = ValidationWorker();
            if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
                throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
            var validator = context?.ActivationAuthorizationSha256.Length > 0 ? null : IssuanceValidator(worker, args[1], context, inputLimits);
            var results = await JsonInvoiceBatch.IssueAsync(batch, (xml, token) => validator is null
                ? CliValidateIssuanceAsync(worker, args[1], args[2], xml, context, token, inputLimits)
                : validator.ValidateAsync(xml, Path.GetFullPath(args[1]), args[2], token), batchLimits);
            var output = JsonSerializer.SerializeToUtf8Bytes(new { documents = results }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var outcome = results.Any(x => x.Outcome == "incomplete") ? "incomplete" : results.Any(x => x.Outcome == "rejected") ? "rejected" : "valid";
            return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome, count = results.Count }), outcome == "valid" ? 0 : outcome == "rejected" ? 2 : 3);
        }, cachePartialBatch: true, shared: shared, checkContext: shared ? () =>
        {
            if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
        } : null, maximumContentBytes: maximumStoredContent);
        if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
            throw new InvalidOperationException("The active validation authorization changed.");
        if (args[4] == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output!);
        else await WriteOutputAsync(args[4], issued.Output!);
        Console.Error.WriteLine(issued.Diagnostic);
        return issued.ExitCode;
    }
    if ((args.Length == 5 && args[0] == "issue-xml") || (args.Length is >= 11 and <= 13 && args[0] == "issue-pdf") ||
        (args.Length == 13 && args[0] == "issue-existing-pdf") || (args.Length == 10 && args[0] == "embed-pdf"))
    {
        var json = args[3] == "-" ? await ReadStandardInputAsync(InvoiceJson.MaximumBytes) : ReadInput(args[3], InvoiceJson.MaximumBytes);
        byte[]? sourcePdf = args[0] is "issue-existing-pdf" or "embed-pdf" ? ReadInput(args[4]) : null;
        byte[]? icc = args[0] == "issue-pdf" ? ReadInput(args[6]) : args[0] == "issue-existing-pdf" ? ReadInput(args[7]) : null;
        byte[]? font = args[0] == "issue-pdf" ? ReadInput(args[7]) : null;
        var outputPath = args[0] is "issue-existing-pdf" or "embed-pdf" ? args[5] : args[4];
        var outputIndex = args[0] is "issue-existing-pdf" or "embed-pdf" ? 5 : 4;
        var assets = new[] { sourcePdf, icc, font }.OfType<byte[]>().ToArray();
        var shared = CliIdempotency.SharedEnabled();
        var activated = CliSharedRules.ActivationConfigured();
        if (activated && !shared && Environment.GetEnvironmentVariable("EINVOICE_IDEMPOTENCY_KEY") is not null)
            throw new InvalidOperationException("Activated issuance with an idempotency key requires shared-v1 mode.");
        var context = shared || activated ? CliSharedContext(args[1], args[2]) : null;
        byte[] fingerprint;
        if (!shared) fingerprint = CliIdempotency.Fingerprint(args, outputIndex, json, assets);
        else if (args[0] == "issue-xml") fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-xml", [], json);
        else if (args[0] == "issue-pdf")
        {
            var selection = CliPresentation(args);
            fingerprint = SharedIssuanceIdempotency.Fingerprint(context!, "issue-pdf", [args[5], selection.Culture.Name, selection.Design.ToString()], json, icc!, font!);
        }
        else
        {
            if (sourcePdf is null || sourcePdf.Length is 0 or > 20_000_000) throw new InvalidDataException("Shared PDF input exceeds the HTTP envelope limit.");
            fingerprint = args[0] == "issue-existing-pdf"
                ? SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "convert"], json, sourcePdf, icc!)
                : SharedIssuanceIdempotency.Fingerprint(context!, "issue-existing-pdf", [args[6], "template"], json, sourcePdf);
        }
        var issued = await CliIdempotency.ExecuteAsync(fingerprint, async () =>
        {
        var worker = ValidationWorker();
        if (string.IsNullOrWhiteSpace(worker) || !Path.IsPathFullyQualified(worker) || !File.Exists(worker))
            throw new InvalidDataException("EINVOICE_VALIDATION_WORKER must identify an available absolute worker executable.");
        var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(json));
        var result = await CliValidateIssuanceAsync(worker, args[1], args[2], xml, context);
        if (!result.IsValid)
        {
            return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), ValidationExit(result));
        }
        byte[] output = xml;
        if (args[0] == "issue-pdf")
        {
            var presentation = CliPresentation(args);
            if (!Path.IsPathFullyQualified(args[8]) || !Path.IsPathFullyQualified(args[9]) || !Path.IsPathFullyQualified(args[10]))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var qpdfWork = Path.Combine(args[10], "qpdf");
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[8], qpdfWork), new QpdfHybridBackend(args[8], qpdfWork),
                new VeraPdfValidator(args[9], Path.Combine(args[10], "verapdf")),
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var generated = InvoiceIssuer.IssueValidated(xml, result, new HybridInvoiceGenerator(writer), args[5], icc!, font!,
                presentation.Culture, presentation.Design);
            if (!generated.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
            }
            output = generated.Pdf!;
        }
        if (args[0] == "issue-existing-pdf")
        {
            if (args.Skip(8).Any(path => !Path.IsPathFullyQualified(path)))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var work = Path.Combine(args[12], "qpdf");
            var pdfA = new VeraPdfValidator(args[10], Path.Combine(args[12], "verapdf"));
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[9], work), new QpdfHybridBackend(args[9], work), pdfA,
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var converter = new GhostscriptPdfA3Converter(args[8], args[9], args[11], Path.Combine(args[12], "convert"), icc!, pdfA);
            var generated = new ExistingPdfHybridIssuer(converter, writer).Issue(sourcePdf!, xml, args[6]);
            if (!generated.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", generated.Issues }), 3);
            }
            output = generated.Pdf!;
        }
        if (args[0] == "embed-pdf")
        {
            if (args.Skip(7).Any(path => !Path.IsPathFullyQualified(path)))
                throw new ArgumentException("Hybrid executables and working directory must be absolute paths.");
            var work = Path.Combine(args[9], "qpdf");
            var writer = new HybridInvoiceWriter(new QpdfHybridWriter(args[7], work), new QpdfHybridBackend(args[7], work),
                new VeraPdfValidator(args[8], Path.Combine(args[9], "verapdf")),
                candidate => candidate.AsSpan().SequenceEqual(xml) ? result : new Result([new Issue("validation", "error", "Invoice bytes changed.")], false));
            var embedded = writer.Write(sourcePdf!, xml, args[6]);
            if (!embedded.Succeeded)
            {
                return new CliIssueArtifact(null, JsonSerializer.Serialize(new { outcome = "incomplete", embedded.Issues }), 3);
            }
            output = embedded.Pdf!;
        }
        return new CliIssueArtifact(output, JsonSerializer.Serialize(new { outcome = result.Outcome, result.Complete, result.Issues }), 0);
        }, shared: shared, checkContext: shared ? () =>
        {
            if (CliSharedContext(args[1], args[2]) != context) throw new InvalidOperationException("Shared validation context changed.");
        } : null);
        if (activated && !shared && CliSharedContext(args[1], args[2]) != context)
            throw new InvalidOperationException("The active validation authorization changed.");
        if (issued.Output is not null)
        {
            if (outputPath == "-") await Console.OpenStandardOutput().WriteAsync(issued.Output);
            else await WriteOutputAsync(outputPath, issued.Output);
        }
        Console.Error.WriteLine(issued.Diagnostic);
        return issued.ExitCode;
    }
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
    if (args.Length is >= 3 and <= 13 && args[0] == "france-cdar-1.4")
    {
        FrenchCdar14InvoiceEvidence? evidence = null;
        FrenchCdar14FlowEvidence? flowEvidence = null;
        FrenchCdar14AnomalyEvidence? anomalyEvidence = null;
        string? codeListPath = null, codeListHash = null;
        string? reasonListPath = null, reasonListHash = null;
        string? transitionEvidencePath = null, transitionPolicyPath = null;
        string? partyPolicyPath = null;
        foreach (var option in args.Skip(3))
        {
            if (option.StartsWith("--invoice-evidence=", StringComparison.Ordinal) && option.Length > "--invoice-evidence=".Length && evidence is null)
            {
                evidence = JsonSerializer.Deserialize<FrenchCdar14InvoiceEvidence>(ReadCdarContextJson(option["--invoice-evidence=".Length..]), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing 1.4 invoice evidence.");
                if (evidence.InputSha256 is not { Length: 64 } || !evidence.InputSha256.All(char.IsAsciiHexDigit) ||
                    evidence.References is null || evidence.References.Count > 10000)
                    throw new InvalidDataException("Invalid 1.4 invoice evidence.");
            }
            else if (option.StartsWith("--transport-evidence=", StringComparison.Ordinal) && option.Length > "--transport-evidence=".Length && flowEvidence is null)
            {
                flowEvidence = JsonSerializer.Deserialize<FrenchCdar14FlowEvidence>(ReadCdarContextJson(option["--transport-evidence=".Length..]), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing 1.4 transport evidence.");
                if (flowEvidence.InputSha256 is not { Length: 64 } || !flowEvidence.InputSha256.All(char.IsAsciiHexDigit) ||
                    flowEvidence.References is null || flowEvidence.References.Count > 10000)
                    throw new InvalidDataException("Invalid 1.4 transport evidence.");
            }
            else if (option.StartsWith("--anomaly-evidence=", StringComparison.Ordinal) && option.Length > "--anomaly-evidence=".Length && anomalyEvidence is null)
            {
                anomalyEvidence = JsonSerializer.Deserialize<FrenchCdar14AnomalyEvidence>(ReadCdarContextJson(option["--anomaly-evidence=".Length..]), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing 1.4 anomaly evidence.");
                if (anomalyEvidence.InputSha256 is not { Length: 64 } || !anomalyEvidence.InputSha256.All(char.IsAsciiHexDigit) ||
                    anomalyEvidence.Events is null || anomalyEvidence.Events.Count > 10000)
                    throw new InvalidDataException("Invalid 1.4 anomaly evidence.");
            }
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && option.Length > "--codelists=".Length && codeListPath is null)
                codeListPath = option["--codelists=".Length..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && option.Length > "--codelists-sha256=".Length && codeListHash is null)
                codeListHash = option["--codelists-sha256=".Length..];
            else if (option.StartsWith("--reason-lists=", StringComparison.Ordinal) && option.Length > "--reason-lists=".Length && reasonListPath is null)
                reasonListPath = option["--reason-lists=".Length..];
            else if (option.StartsWith("--reason-lists-sha256=", StringComparison.Ordinal) && option.Length > "--reason-lists-sha256=".Length && reasonListHash is null)
                reasonListHash = option["--reason-lists-sha256=".Length..];
            else if (option.StartsWith("--transition-evidence=", StringComparison.Ordinal) && option.Length > "--transition-evidence=".Length && transitionEvidencePath is null)
                transitionEvidencePath = option["--transition-evidence=".Length..];
            else if (option.StartsWith("--transition-policy=", StringComparison.Ordinal) && option.Length > "--transition-policy=".Length && transitionPolicyPath is null)
                transitionPolicyPath = option["--transition-policy=".Length..];
            else if (option.StartsWith("--party-policy=", StringComparison.Ordinal) && option.Length > "--party-policy=".Length && partyPolicyPath is null)
                partyPolicyPath = option["--party-policy=".Length..];
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null)) return Usage();
        if ((reasonListPath is null) != (reasonListHash is null)) return Usage();
        if ((transitionEvidencePath is null) != (transitionPolicyPath is null)) return Usage();
        var codeLists = codeListPath is null ? null : FrenchReporting14CodeLists.Load(ReadInput(codeListPath, 16_000_000), codeListHash!);
        var reasonLists = reasonListPath is null ? null : FrenchCdar14ReasonLists.Load(ReadInput(reasonListPath, 16_000_000), reasonListHash!);
        var package = PortableRulePackage.LoadWithTrustedManifestHash(args[1], FrenchCdar14Validator.ManifestSha256);
        var cdarXml = ReadInput(args[2]);
        var result = FrenchCdar14Validator.Check(cdarXml, package, new Validator(new SaxonSchematron()), evidence, flowEvidence, anomalyEvidence, codeLists, reasonLists);
        if (transitionEvidencePath is not null)
        {
            var transitionEvidence = JsonSerializer.Deserialize<FrenchCdarTransitionEvidence15>(ReadCdarContextJson(transitionEvidencePath), CdarContextOptions())
                ?? throw new InvalidDataException("Missing CDAR transition evidence.");
            var transitionPolicy = JsonSerializer.Deserialize<FrenchCdarTransitionPolicy15>(ReadCdarContextJson(transitionPolicyPath!), CdarContextOptions())
                ?? throw new InvalidDataException("Missing CDAR transition policy.");
            result = FrenchCdar15Transitions.Apply14(result, cdarXml, transitionEvidence, transitionPolicy);
        }
        if (partyPolicyPath is not null)
        {
            var partyPolicy = JsonSerializer.Deserialize<FrenchCdarPartyPolicy>(ReadCdarContextJson(partyPolicyPath), CdarContextOptions())
                ?? throw new InvalidDataException("Missing CDAR party policy.");
            result = FrenchCdarPartyPolicyChecks.Apply14(result, cdarXml, partyPolicy);
        }
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length == 3 && args[0] == "france-cdar-reporting-periods")
    {
        var result = FrenchCdar15Supplement.CheckReportingPeriods(ReadInput(args[1]), ReadReportingPeriods(args[2]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "reporting-period-context-only", result.Complete, result.Issues }));
        return !result.Complete ? 3 : result.Issues.Count > 0 ? 2 : 0;
    }
    if (args.Length > 0 && args[0] == "france-reporting-1.5-create")
    {
        if (args.Length is < 4 or > 7 || args[1] is not ("10.1" or "10.2" or "10.3" or "10.4")) return Usage();
        string? schemaPath = null, schemaHash = null;
        DateOnly? schemaDate = null;
        foreach (var option in args.Skip(4))
        {
            if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
            else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
            else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) schemaDate = date;
            else return Usage();
        }
        if ((schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null)) return Usage();
        var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
        if (schemaDate is DateOnly assessmentDate) schema = schema!.WithAssessmentDate(assessmentDate);
        var document = CliFrenchReporting.Create(args[1], ReadInput(args[2]), schema);
        await WriteOutputAsync(args[3], document.Xml, privateFile: true, overwrite: false);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = $"selected-flow-{args[1]}", document.OutputSha256,
            document.SelectedSchemaChecked, document.SchemaDescriptorSha256, document.FullCoverageEstablished }));
        return 0;
    }
    if (args.Length is >= 3 and <= 24 && args[0] == "france-reporting-1.4-package")
    {
        string? currencyPath = null, taxCurrencyPath = null, invoiceContextPath = null, vatOptionPath = null, declarantPath = null, registrationPath = null, invoiceHistoryPath = null, transmissionHistoryPath = null, codeListPath = null, codeListHash = null, ecoNotePath = null, legalFieldsPath = null, deliveryPath = null, deliveryTimingPath = null, timeBasisPath = null, creationPath = null, foreignPath = null, marginPath = null, numberingPath = null, businessPath = null;
        DateOnly? controlDate = null;
        foreach (var option in args.Skip(3))
        {
            if (option.StartsWith("--payment-currencies=", StringComparison.Ordinal) && currencyPath is null && option.Length > "--payment-currencies=".Length)
                currencyPath = option["--payment-currencies=".Length..];
            else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > "--tax-currencies=".Length)
                taxCurrencyPath = option["--tax-currencies=".Length..];
            else if (option.StartsWith("--invoice-context=", StringComparison.Ordinal) && invoiceContextPath is null && option.Length > "--invoice-context=".Length)
                invoiceContextPath = option["--invoice-context=".Length..];
            else if (option.StartsWith("--vat-options=", StringComparison.Ordinal) && vatOptionPath is null && option.Length > "--vat-options=".Length)
                vatOptionPath = option["--vat-options=".Length..];
            else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > "--declarant-context=".Length)
                declarantPath = option["--declarant-context=".Length..];
            else if (option.StartsWith("--registration-context=", StringComparison.Ordinal) && registrationPath is null && option.Length > "--registration-context=".Length)
                registrationPath = option["--registration-context=".Length..];
            else if (option.StartsWith("--invoice-history=", StringComparison.Ordinal) && invoiceHistoryPath is null && option.Length > "--invoice-history=".Length)
                invoiceHistoryPath = option["--invoice-history=".Length..];
            else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length)
                transmissionHistoryPath = option["--transmission-history=".Length..];
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > "--codelists=".Length)
                codeListPath = option["--codelists=".Length..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > "--codelists-sha256=".Length)
                codeListHash = option["--codelists-sha256=".Length..];
            else if (option.StartsWith("--eco-note-context=", StringComparison.Ordinal) && ecoNotePath is null && option.Length > "--eco-note-context=".Length)
                ecoNotePath = option["--eco-note-context=".Length..];
            else if (option.StartsWith("--legal-fields-context=", StringComparison.Ordinal) && legalFieldsPath is null && option.Length > "--legal-fields-context=".Length)
                legalFieldsPath = option["--legal-fields-context=".Length..];
            else if (option.StartsWith("--delivery-context=", StringComparison.Ordinal) && deliveryPath is null && option.Length > "--delivery-context=".Length)
                deliveryPath = option["--delivery-context=".Length..];
            else if (option.StartsWith("--delivery-date-context=", StringComparison.Ordinal) && deliveryTimingPath is null && option.Length > "--delivery-date-context=".Length)
                deliveryTimingPath = option["--delivery-date-context=".Length..];
            else if (option.StartsWith("--time-basis-context=", StringComparison.Ordinal) && timeBasisPath is null && option.Length > "--time-basis-context=".Length)
                timeBasisPath = option["--time-basis-context=".Length..];
            else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length)
                creationPath = option["--creation-context=".Length..];
            else if (option.StartsWith("--foreign-context=", StringComparison.Ordinal) && foreignPath is null && option.Length > "--foreign-context=".Length)
                foreignPath = option["--foreign-context=".Length..];
            else if (option.StartsWith("--margin-context=", StringComparison.Ordinal) && marginPath is null && option.Length > "--margin-context=".Length)
                marginPath = option["--margin-context=".Length..];
            else if (option.StartsWith("--numbering-context=", StringComparison.Ordinal) && numberingPath is null && option.Length > "--numbering-context=".Length)
                numberingPath = option["--numbering-context=".Length..];
            else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessPath is null && option.Length > "--business-context=".Length)
                businessPath = option["--business-context=".Length..];
            else if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                DateOnly.TryParseExact(option["--control-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null)) return Usage();
        var package = FrenchReporting14Package.Load(args[1]);
        var codeLists = codeListPath is null ? null : FrenchReporting14CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var ecoNotes = ecoNotePath is null ? null : ReadReportingEcoNotes(ecoNotePath);
        var currency = currencyPath is null ? null : ReadTaxCurrencies(currencyPath);
        var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
        var invoiceContext = invoiceContextPath is null ? null : ReadReportingInvoiceContext(invoiceContextPath);
        var vatOptions = vatOptionPath is null ? null : ReadVatOptions(vatOptionPath);
        var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
        var registration = registrationPath is null ? null : ReadReportingRegistration(registrationPath);
        var invoiceHistory = invoiceHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14InvoiceHistory>(invoiceHistoryPath);
        var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14TransmissionHistory>(transmissionHistoryPath);
        var legalFields = legalFieldsPath is null ? null : ReadReportingLegalFields(legalFieldsPath);
        var delivery = deliveryPath is null ? null : ReadReportingDelivery(deliveryPath);
        var deliveryTiming = deliveryTimingPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14DeliveryTimingEvidence>(deliveryTimingPath);
        var timeBasis = timeBasisPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14TimeBasisEvidence>(timeBasisPath);
        var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
        var foreign = foreignPath is null ? null : ReadReportingForeign(foreignPath);
        var margin = marginPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingMarginEvidence>(marginPath);
        var numbering = numberingPath is null ? null : ReadReportingNumbering(numberingPath);
        var business = businessPath is null ? null : ReadFrenchExternalEvidence<FrenchReporting14BusinessEvidence>(businessPath);
        var result = package.Check(ReadInput(args[2]), null, currency, taxCurrency, invoiceContext, vatOptions, controlDate, declarant, registration, invoiceHistory, transmissionHistory, null, ecoNotes, legalFields, delivery, deliveryTiming, timeBasis, creation, foreign, margin, numbering, codeLists, business);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length == 2 && args[0] == "france-reporting-1.4-transmission-check")
    {
        var result = FrenchReporting14Validator.CheckTransmissionFields(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-fnfe-1.4-transmission-fields-only", result.Complete, result.Issues }));
        return result.Issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : result.Complete ? 0 : 3;
    }
    if (args.Length >= 3 && args[0] == "france-payment-reporting-1.5-composite")
    {
        DateOnly? controlDate = null, schemaDate = null;
        string? taxCurrencyPath = null, schemaPath = null, schemaHash = null, codeListPath = null, codeListHash = null, declarantPath = null, timestampPath = null, creationPath = null, transmissionHistoryPath = null, publicPlatformPath = null;
        foreach (var option in args.Skip(2))
        {
            if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
            else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > 17) taxCurrencyPath = option[17..];
            else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > 20) declarantPath = option[20..];
            else if (option.StartsWith("--timestamp-context=", StringComparison.Ordinal) && timestampPath is null && option.Length > 20) timestampPath = option[20..];
            else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length) creationPath = option["--creation-context=".Length..];
            else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length) transmissionHistoryPath = option["--transmission-history=".Length..];
            else if (option.StartsWith("--public-platform-context=", StringComparison.Ordinal) && publicPlatformPath is null && option.Length > "--public-platform-context=".Length) publicPlatformPath = option["--public-platform-context=".Length..];
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > 12) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > 19) codeListHash = option[19..];
            else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
            else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
            else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                     DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
            else return Usage();
        }
        if (controlDate is null || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (codeListPath is null) != (codeListHash is null)) return Usage();
        var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
        var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
        if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
        var timestamp = timestampPath is null ? null : ReadReportingTimestamp(timestampPath);
        var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
        var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingTransmissionHistory>(transmissionHistoryPath);
        var publicPlatform = publicPlatformPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingPublicPlatformEvidence>(publicPlatformPath);
        var result = FrenchPaymentReporting15Composite.Check(ReadInput(args[1]), controlDate.Value, null, taxCurrency, schema, codeLists, declarant, timestamp, new FrenchReportingExternalEvidence(creation) { TransmissionHistory = transmissionHistory, PublicPlatform = publicPlatform });
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length == 3 && args[0] == "france-payment-reporting-1.5-check")
    {
        if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
            !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var controlDate)) return Usage();
        var result = FrenchPaymentReporting15Validator.Check(ReadInput(args[1]), controlDate);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-payment-reporting-fields-only", result.Complete, result.Issues }));
        return result.Issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : result.Complete ? 0 : 3;
    }
    if (args.Length >= 4 && args[0] == "france-transaction-reporting-1.5-composite")
    {
        DateOnly? controlDate = null, schemaDate = null;
        bool? sellerDeclaration = null;
        string? priorPath = null;
        string? codeListPath = null, codeListHash = null, taxCurrencyPath = null, schemaPath = null, schemaHash = null, vatOptionPath = null, deliveryPath = null, profilePath = null, registrationPath = null, invoiceContextPath = null, foreignPath = null, declarantPath = null, ecoNotePath = null, numberingPath = null, timestampPath = null, legalFieldsPath = null, creationPath = null, marginPath = null, transmissionHistoryPath = null, publicPlatformPath = null;
        foreach (var option in args.Skip(2))
        {
            if (option.StartsWith("--control-date=", StringComparison.Ordinal) && controlDate is null &&
                DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) controlDate = date;
            else if (option == "--seller-declaration" && sellerDeclaration is null) sellerDeclaration = true;
            else if (option == "--other-declaration" && sellerDeclaration is null) sellerDeclaration = false;
            else if (option.StartsWith("--prior-identities=", StringComparison.Ordinal) && priorPath is null && option.Length > 19) priorPath = option[19..];
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null && option.Length > 12) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null && option.Length > 19) codeListHash = option[19..];
            else if (option.StartsWith("--tax-currencies=", StringComparison.Ordinal) && taxCurrencyPath is null && option.Length > 17) taxCurrencyPath = option[17..];
            else if (option.StartsWith("--vat-options=", StringComparison.Ordinal) && vatOptionPath is null && option.Length > 14) vatOptionPath = option[14..];
            else if (option.StartsWith("--delivery-context=", StringComparison.Ordinal) && deliveryPath is null && option.Length > 19) deliveryPath = option[19..];
            else if (option.StartsWith("--source-profiles=", StringComparison.Ordinal) && profilePath is null && option.Length > 18) profilePath = option[18..];
            else if (option.StartsWith("--registration-context=", StringComparison.Ordinal) && registrationPath is null && option.Length > 23) registrationPath = option[23..];
            else if (option.StartsWith("--invoice-context=", StringComparison.Ordinal) && invoiceContextPath is null && option.Length > 18) invoiceContextPath = option[18..];
            else if (option.StartsWith("--foreign-context=", StringComparison.Ordinal) && foreignPath is null && option.Length > 18) foreignPath = option[18..];
            else if (option.StartsWith("--declarant-context=", StringComparison.Ordinal) && declarantPath is null && option.Length > 20) declarantPath = option[20..];
            else if (option.StartsWith("--eco-note-context=", StringComparison.Ordinal) && ecoNotePath is null && option.Length > 19) ecoNotePath = option[19..];
            else if (option.StartsWith("--numbering-context=", StringComparison.Ordinal) && numberingPath is null && option.Length > 20) numberingPath = option[20..];
            else if (option.StartsWith("--timestamp-context=", StringComparison.Ordinal) && timestampPath is null && option.Length > 20) timestampPath = option[20..];
            else if (option.StartsWith("--creation-context=", StringComparison.Ordinal) && creationPath is null && option.Length > "--creation-context=".Length) creationPath = option["--creation-context=".Length..];
            else if (option.StartsWith("--transmission-history=", StringComparison.Ordinal) && transmissionHistoryPath is null && option.Length > "--transmission-history=".Length) transmissionHistoryPath = option["--transmission-history=".Length..];
            else if (option.StartsWith("--public-platform-context=", StringComparison.Ordinal) && publicPlatformPath is null && option.Length > "--public-platform-context=".Length) publicPlatformPath = option["--public-platform-context=".Length..];
            else if (option.StartsWith("--margin-context=", StringComparison.Ordinal) && marginPath is null && option.Length > "--margin-context=".Length) marginPath = option["--margin-context=".Length..];
            else if (option.StartsWith("--legal-fields-context=", StringComparison.Ordinal) && legalFieldsPath is null && option.Length > 23) legalFieldsPath = option[23..];
            else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
            else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
            else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                     DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
            else return Usage();
        }
        if (controlDate is null || sellerDeclaration is null || (codeListPath is null) != (codeListHash is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null)) return Usage();
        var prior = priorPath is null ? null : ReadPriorInvoiceIdentities(priorPath);
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var taxCurrency = taxCurrencyPath is null ? null : ReadTaxCurrencies(taxCurrencyPath);
        var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
        if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
        var vatOptions = vatOptionPath is null ? null : ReadVatOptions(vatOptionPath);
        var delivery = deliveryPath is null ? null : ReadReportingDelivery(deliveryPath);
        var profiles = profilePath is null ? null : ReadReportingProfiles(profilePath);
        var registration = registrationPath is null ? null : ReadReportingRegistration(registrationPath);
        var invoiceContext = invoiceContextPath is null ? null : ReadReportingInvoiceContext(invoiceContextPath);
        var foreign = foreignPath is null ? null : ReadReportingForeign(foreignPath);
        var declarant = declarantPath is null ? null : ReadReportingDeclarant(declarantPath);
        var ecoNotes = ecoNotePath is null ? null : ReadReportingEcoNotes(ecoNotePath);
        var numbering = numberingPath is null ? null : ReadReportingNumbering(numberingPath);
        var timestamp = timestampPath is null ? null : ReadReportingTimestamp(timestampPath);
        var legalFields = legalFieldsPath is null ? null : ReadReportingLegalFields(legalFieldsPath);
        var creation = creationPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingCreationEvidence>(creationPath);
        var transmissionHistory = transmissionHistoryPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingTransmissionHistory>(transmissionHistoryPath);
        var publicPlatform = publicPlatformPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingPublicPlatformEvidence>(publicPlatformPath);
        var margin = marginPath is null ? null : ReadFrenchExternalEvidence<FrenchReportingMarginEvidence>(marginPath);
        var result = FrenchTransactionReporting15Composite.Check(ReadInput(args[1]), controlDate.Value, sellerDeclaration, prior, null, codeLists, taxCurrency, schema, vatOptions, delivery, profiles, registration, invoiceContext, foreign, declarant, ecoNotes, numbering, timestamp, legalFields, new FrenchReportingExternalEvidence(creation, margin) { TransmissionHistory = transmissionHistory, PublicPlatform = publicPlatform });
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-transaction-reporting-1.5-check")
    {
        DateOnly? controlDate = null;
        if (args.Length == 3)
        {
            if (!args[2].StartsWith("--control-date=", StringComparison.Ordinal) ||
                !DateOnly.TryParseExact(args[2][15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate)) return Usage();
            controlDate = parsedDate;
        }
        var xml = ReadInput(args[1]);
        var result = FrenchTransactionReporting15Validator.Check(xml);
        var references = FrenchTransactionReporting15Validator.CheckReferences(xml);
        var numbers = FrenchTransactionReporting15Validator.CheckNumbers(xml);
        var dates = controlDate is null ? null : FrenchTransactionReporting15Validator.CheckDates(xml, controlDate.Value);
        var issues = result.Issues.Concat(references.Issues).Concat(numbers.Issues).Concat(dates?.Issues ?? []).ToArray();
        var complete = result.Complete && references.Complete && numbers.Complete && (dates?.Complete ?? true);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-transaction-reporting-fields-only", Complete = complete, Issues = issues }));
        return issues.Any(i => i.Severity == "error" && i.Rule is not null) ? 2 : complete ? 0 : 3;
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
    if (args.Length is >= 3 and <= 7 && args[0] == "france-grouped-invoice-to-report-1.5")
    {
        string? sourcePath = null, sourceHash = null, targetPath = null, targetHash = null;
        foreach (var option in args.Skip(3))
        {
            if (option.StartsWith("--source-schema=", StringComparison.Ordinal) && sourcePath is null) sourcePath = option[16..];
            else if (option.StartsWith("--source-schema-sha256=", StringComparison.Ordinal) && sourceHash is null) sourceHash = option[23..];
            else if (option.StartsWith("--target-schema=", StringComparison.Ordinal) && targetPath is null) targetPath = option[16..];
            else if (option.StartsWith("--target-schema-sha256=", StringComparison.Ordinal) && targetHash is null) targetHash = option[23..];
            else return Usage();
        }
        if ((sourcePath is null) != (sourceHash is null) || (targetPath is null) != (targetHash is null)) return Usage();
        var sourceSchema = sourcePath is null ? null : FrenchExchangeSchemaValidator.Load(sourcePath, ReadInput(Path.Combine(sourcePath, "schema-definition.json")), sourceHash!);
        var targetSchema = targetPath is null ? null : FrenchExchangeSchemaValidator.Load(targetPath, ReadInput(Path.Combine(targetPath, "schema-definition.json")), targetHash!);
        var result = FrenchGroupedInvoiceReporting15.Create(ReadInput(args[1]), ReadGroupedReportingContext(args[2]), sourceSchema, targetSchema);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-grouped-flow-10.1", result.Complete, result.FullCoverageEstablished, result.SourceSchemaChecked, result.SourceSchemaDescriptorSha256,
            Documents = result.Documents.Select(d => new { d.InvoiceId, d.SourceSha256, d.Document.SelectedSchemaChecked, d.Document.SchemaDescriptorSha256, Xml = System.Text.Encoding.UTF8.GetString(d.Document.Xml) }), result.Issues }));
        return result.Complete ? 0 : 3;
    }
    if (args.Length is >= 3 and <= 7 && args[0] == "france-invoice-to-report-1.5")
    {
        string? sourcePath = null, sourceHash = null, targetPath = null, targetHash = null;
        foreach (var option in args.Skip(3))
        {
            if (option.StartsWith("--source-schema=", StringComparison.Ordinal) && sourcePath is null) sourcePath = option[16..];
            else if (option.StartsWith("--source-schema-sha256=", StringComparison.Ordinal) && sourceHash is null) sourceHash = option[23..];
            else if (option.StartsWith("--target-schema=", StringComparison.Ordinal) && targetPath is null) targetPath = option[16..];
            else if (option.StartsWith("--target-schema-sha256=", StringComparison.Ordinal) && targetHash is null) targetHash = option[23..];
            else return Usage();
        }
        if ((sourcePath is null) != (sourceHash is null) || (targetPath is null) != (targetHash is null)) return Usage();
        var sourceSchema = sourcePath is null ? null : FrenchExchangeSchemaValidator.Load(sourcePath, ReadInput(Path.Combine(sourcePath, "schema-definition.json")), sourceHash!);
        var targetSchema = targetPath is null ? null : FrenchExchangeSchemaValidator.Load(targetPath, ReadInput(Path.Combine(targetPath, "schema-definition.json")), targetHash!);
        var result = FrenchOrdinaryInvoiceReporting15.Create(ReadInput(args[1]), ReadOrdinaryReportingContext(args[2]), sourceSchema, targetSchema);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-flow-10.1", result.Complete, result.SourceSchemaChecked, result.SourceSchemaDescriptorSha256,
            TargetSchemaChecked = result.Document?.SelectedSchemaChecked ?? false, TargetSchemaDescriptorSha256 = result.Document?.SchemaDescriptorSha256,
            FullCoverageEstablished = result.Document?.FullCoverageEstablished ?? false,
            Xml = result.Document is null ? null : System.Text.Encoding.UTF8.GetString(result.Document.Xml), result.Issues }));
        return result.Complete ? 0 : 3;
    }
    if ((args.Length == 4 || args.Length == 5 && args[4] == "--large-input") && args[0] == "france-schema-check")
    {
        var definition = ReadInput(Path.Combine(args[1], "schema-definition.json"));
        var validator = FrenchExchangeSchemaValidator.Load(args[1], definition, args[2]);
        var limits = args.Length == 5 ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var result = validator.Check(ReadInput(args[3], limits.MaxBytes), limits);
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
    if (args.Length >= 3 && args[0] == "france-1.4-invoice")
    {
        string? manifestHash = null, publicKeyPath = null, signaturePath = null, contextPath = null;
        DateOnly? paymentDate = null;
        foreach (var option in args.Skip(3))
        {
            if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && manifestHash is null) manifestHash = option["--manifest-sha256=".Length..];
            else if (option.StartsWith("--public-key=", StringComparison.Ordinal) && publicKeyPath is null) publicKeyPath = option["--public-key=".Length..];
            else if (option.StartsWith("--signature=", StringComparison.Ordinal) && signaturePath is null) signaturePath = option["--signature=".Length..];
            else if (option.StartsWith("--payment-date=", StringComparison.Ordinal) && paymentDate is null && DateOnly.TryParseExact(option["--payment-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate)) paymentDate = parsedPaymentDate;
            else if (option.StartsWith("--context=", StringComparison.Ordinal) && contextPath is null && option.Length > "--context=".Length) contextPath = option["--context=".Length..];
            else return Usage();
        }
        if ((manifestHash is null && (publicKeyPath is null || signaturePath is null)) ||
            (manifestHash is not null && (publicKeyPath is not null || signaturePath is not null))) return Usage();
        var invoice = ReadInput(args[2], FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits.MaxBytes);
        var paymentEvidence = paymentDate is null ? null : new FrenchInvoice14PaymentEvidence(Convert.ToHexString(SHA256.HashData(invoice)), paymentDate.Value);
        FrenchInvoice14ExternalEvidence? context = null;
        if (contextPath is not null)
        {
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, MaxDepth = 8 };
            options.Converters.Add(new JsonStringEnumConverter<FrenchNoteMeaning>(allowIntegerValues: false));
            context = JsonSerializer.Deserialize<FrenchInvoice14ExternalEvidence>(ReadCdarContextJson(contextPath), options)
                ?? throw new InvalidDataException("Missing French invoice context.");
        }
        var check = new FrenchInvoice14Validator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash)).Check(invoice, paymentEvidence, context);
        Console.WriteLine(JsonSerializer.Serialize(check, new JsonSerializerOptions { WriteIndented = true }));
        return check.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };
    }

    if (args.Length >= 4 && args[0] == "france-1.5-invoice" &&
        (args[3] is "--b2c-international" or "--other-processing"))
    {
        bool? listed = null;
        bool? buyerListed = null;
        bool? franchise = null;
        bool? b2b = null;
        bool? expectsStatuses = null;
        bool? sellerSirenActive = null, buyerSirenActive = null;
        bool? duplicate = null;
        DateOnly? invoiceDate = null, validationDate = null, actualPaymentDate = null, schemaDate = null;
        FrenchInvoice15CurrencyPrecision? currencyPrecision = null;
        string? vatInclusivePath = null, currencyPrecisionPath = null, currencyPrecisionHash = null, accountingVatPath = null, vatCategoryPath = null, cardDatePath = null, boundNoteMeaningsPath = null, boundNoteContentPath = null, sellerDirectoryPath = null, buyerDirectoryPath = null;
        string? priceChangePath = null, adjustmentMeaningPath = null, effectivePricePath = null, typedPriceVatPath = null, vatBreakdownPath = null, vatAdjustmentPath = null, vatTotalPath = null;
        var chorus = false;
        var largeInput = false;
        string? codeListPath = null, codeListHash = null, groupGrossPath = null, noteMeaningsPath = null, businessContextPath = null, deliverySirensPath = null, noteContentPath = null, chorusBuyerSiren = null, chorusDirectoryPath = null, sellerLegalSiren = null, buyerLegalSiren = null, publicKeyPath = null, signaturePath = null, manifestHash = null, schemaPath = null, schemaHash = null, correctionEvidencePath = null;
        foreach (var option in args.Skip(4))
        {
            if (option is "--seller-listed" or "--seller-not-listed")
            {
                if (listed is not null) return Usage();
                listed = option == "--seller-listed";
            }
            else if (option == "--chorus-pro" && !chorus) chorus = true;
            else if (option == "--large-input" && !largeInput) largeInput = true;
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
            else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
            else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
            else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                     DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
            else if (option.StartsWith("--public-key=", StringComparison.Ordinal) && publicKeyPath is null) publicKeyPath = option["--public-key=".Length..];
            else if (option.StartsWith("--signature=", StringComparison.Ordinal) && signaturePath is null) signaturePath = option["--signature=".Length..];
            else if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && manifestHash is null && option.Length > "--manifest-sha256=".Length) manifestHash = option["--manifest-sha256=".Length..];
            else if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && groupGrossPath is null) groupGrossPath = option[14..];
            else if (option.StartsWith("--correction-evidence=", StringComparison.Ordinal) && correctionEvidencePath is null && option.Length > "--correction-evidence=".Length) correctionEvidencePath = option["--correction-evidence=".Length..];
            else if (option.StartsWith("--note-meanings=", StringComparison.Ordinal) && noteMeaningsPath is null) noteMeaningsPath = option[16..];
            else if (option.StartsWith("--note-meanings-evidence=", StringComparison.Ordinal) && boundNoteMeaningsPath is null && option.Length > "--note-meanings-evidence=".Length) boundNoteMeaningsPath = option["--note-meanings-evidence=".Length..];
            else if (option.StartsWith("--seller-directory-evidence=", StringComparison.Ordinal) && sellerDirectoryPath is null && option.Length > "--seller-directory-evidence=".Length) sellerDirectoryPath = option["--seller-directory-evidence=".Length..];
            else if (option.StartsWith("--buyer-directory-evidence=", StringComparison.Ordinal) && buyerDirectoryPath is null && option.Length > "--buyer-directory-evidence=".Length) buyerDirectoryPath = option["--buyer-directory-evidence=".Length..];
            else if (option.StartsWith("--required-note-content=", StringComparison.Ordinal) && noteContentPath is null) noteContentPath = option[24..];
            else if (option.StartsWith("--required-note-content-evidence=", StringComparison.Ordinal) && boundNoteContentPath is null && option.Length > "--required-note-content-evidence=".Length) boundNoteContentPath = option["--required-note-content-evidence=".Length..];
            else if (option.StartsWith("--chorus-buyer-siren=", StringComparison.Ordinal) && chorusBuyerSiren is null) chorusBuyerSiren = option["--chorus-buyer-siren=".Length..];
            else if (option.StartsWith("--seller-legal-siren=", StringComparison.Ordinal) && sellerLegalSiren is null) sellerLegalSiren = option["--seller-legal-siren=".Length..];
            else if (option.StartsWith("--buyer-legal-siren=", StringComparison.Ordinal) && buyerLegalSiren is null) buyerLegalSiren = option["--buyer-legal-siren=".Length..];
            else if (option.StartsWith("--chorus-directory=", StringComparison.Ordinal) && chorusDirectoryPath is null) chorusDirectoryPath = option["--chorus-directory=".Length..];
            else if (option.StartsWith("--business-context=", StringComparison.Ordinal) && businessContextPath is null) businessContextPath = option[19..];
            else if (option.StartsWith("--delivery-sirens=", StringComparison.Ordinal) && deliverySirensPath is null) deliverySirensPath = option[18..];
            else if (option.StartsWith("--price-change-evidence=", StringComparison.Ordinal) && priceChangePath is null && option.Length > "--price-change-evidence=".Length) priceChangePath = option["--price-change-evidence=".Length..];
            else if (option.StartsWith("--adjustment-meaning-evidence=", StringComparison.Ordinal) && adjustmentMeaningPath is null && option.Length > "--adjustment-meaning-evidence=".Length) adjustmentMeaningPath = option["--adjustment-meaning-evidence=".Length..];
            else if (option.StartsWith("--effective-price-evidence=", StringComparison.Ordinal) && effectivePricePath is null && option.Length > "--effective-price-evidence=".Length) effectivePricePath = option["--effective-price-evidence=".Length..];
            else if (option.StartsWith("--typed-price-vat-evidence=", StringComparison.Ordinal) && typedPriceVatPath is null && option.Length > "--typed-price-vat-evidence=".Length) typedPriceVatPath = option["--typed-price-vat-evidence=".Length..];
            else if (option.StartsWith("--vat-breakdown-evidence=", StringComparison.Ordinal) && vatBreakdownPath is null && option.Length > "--vat-breakdown-evidence=".Length) vatBreakdownPath = option["--vat-breakdown-evidence=".Length..];
            else if (option.StartsWith("--vat-inclusive-total=", StringComparison.Ordinal) && vatTotalPath is null && option.Length > "--vat-inclusive-total=".Length) vatTotalPath = option["--vat-inclusive-total=".Length..];
            else if (option.StartsWith("--vat-inclusive-adjustments=", StringComparison.Ordinal) && vatAdjustmentPath is null && option.Length > "--vat-inclusive-adjustments=".Length) vatAdjustmentPath = option["--vat-inclusive-adjustments=".Length..];
            else if (option.StartsWith("--accounting-vat-evidence=", StringComparison.Ordinal) && accountingVatPath is null && option.Length > "--accounting-vat-evidence=".Length) accountingVatPath = option["--accounting-vat-evidence=".Length..];
            else if (option.StartsWith("--vat-category-evidence=", StringComparison.Ordinal) && vatCategoryPath is null && option.Length > "--vat-category-evidence=".Length) vatCategoryPath = option["--vat-category-evidence=".Length..];
            else if (option.StartsWith("--card-date-evidence=", StringComparison.Ordinal) && cardDatePath is null && option.Length > "--card-date-evidence=".Length) cardDatePath = option["--card-date-evidence=".Length..];
            else if (option.StartsWith("--vat-inclusive-lines=", StringComparison.Ordinal) && vatInclusivePath is null && option.Length > "--vat-inclusive-lines=".Length) vatInclusivePath = option["--vat-inclusive-lines=".Length..];
            else if (option.StartsWith("--currency-precision-list=", StringComparison.Ordinal) && currencyPrecisionPath is null && option.Length > "--currency-precision-list=".Length) currencyPrecisionPath = option["--currency-precision-list=".Length..];
            else if (option.StartsWith("--currency-precision-sha256=", StringComparison.Ordinal) && currencyPrecisionHash is null && option.Length > "--currency-precision-sha256=".Length) currencyPrecisionHash = option["--currency-precision-sha256=".Length..];
            else if (option.StartsWith("--currency-precision=", StringComparison.Ordinal) && currencyPrecision is null)
            {
                var value = option["--currency-precision=".Length..];
                if (value.Length != 5 || value[3] != ':' || value[4] is < '0' or > '6' || value[..3].Any(c => c is < 'A' or > 'Z')) return Usage();
                currencyPrecision = new(value[..3], value[4] - '0');
            }
            else if (option.StartsWith("--invoice-date=", StringComparison.Ordinal) && invoiceDate is null &&
                     DateOnly.TryParseExact(option[15..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedInvoiceDate)) invoiceDate = parsedInvoiceDate;
            else if (option.StartsWith("--validation-date=", StringComparison.Ordinal) && validationDate is null &&
                     DateOnly.TryParseExact(option[18..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedValidationDate)) validationDate = parsedValidationDate;
            else if (option.StartsWith("--actual-payment-date=", StringComparison.Ordinal) && actualPaymentDate is null &&
                     DateOnly.TryParseExact(option["--actual-payment-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate)) actualPaymentDate = parsedPaymentDate;
            else if (option is "--duplicate" or "--not-duplicate")
            {
                if (duplicate is not null) return Usage();
                duplicate = option == "--duplicate";
            }
            else return Usage();
        }
        if ((codeListPath is null) != (codeListHash is null) || (currencyPrecisionPath is null) != (currencyPrecisionHash is null) || (publicKeyPath is null) != (signaturePath is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (noteMeaningsPath is not null && boundNoteMeaningsPath is not null) || (noteContentPath is not null && boundNoteContentPath is not null) || (sellerDirectoryPath is not null && sellerSirenActive is not null) || (buyerDirectoryPath is not null && buyerSirenActive is not null) || ((buyerListed is not null || chorusBuyerSiren is not null || chorusDirectoryPath is not null) && !chorus) || (b2b == true && args[3] == "--b2c-international")) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var precisionTable = currencyPrecisionPath is null ? null : FrenchInvoice15CurrencyPrecisionTable.Load(ReadInput(currencyPrecisionPath, 1_000_000), currencyPrecisionHash!);
        var inputLimits = FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits;
        var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
        if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
        var validator = new French15CompositeValidator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash), null, inputLimits, schema);
        var invoiceContext = invoiceDate is null && validationDate is null && duplicate is null && currencyPrecision is null && precisionTable is null && vatInclusivePath is null && priceChangePath is null && adjustmentMeaningPath is null && effectivePricePath is null && typedPriceVatPath is null && vatBreakdownPath is null && vatAdjustmentPath is null && vatTotalPath is null && accountingVatPath is null && vatCategoryPath is null && cardDatePath is null && boundNoteMeaningsPath is null && boundNoteContentPath is null && sellerDirectoryPath is null && buyerDirectoryPath is null ? null :
            new FrenchInvoiceContext15Evidence(invoiceDate, validationDate, duplicate)
            {
                AccountingVat = accountingVatPath is null ? null : ReadLinePriceEvidence<FrenchAccountingVat15Evidence>(accountingVatPath),
                VatCategory = vatCategoryPath is null ? null : ReadLinePriceEvidence<FrenchVatCategory15Evidence>(vatCategoryPath),
                NoteMeanings = boundNoteMeaningsPath is null ? null : ReadBoundNoteMeanings(boundNoteMeaningsPath),
                RequiredNoteContent = boundNoteContentPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15NoteContentEvidence>(boundNoteContentPath),
                SellerDirectory = sellerDirectoryPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15DirectoryEvidence>(sellerDirectoryPath),
                BuyerDirectory = buyerDirectoryPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15DirectoryEvidence>(buyerDirectoryPath),
                CurrencyPrecision = currencyPrecision,
                CurrencyPrecisionTable = precisionTable,
                VatInclusiveLines = vatInclusivePath is null ? null : ReadVatInclusiveLines(vatInclusivePath),
                PriceChangeLines = priceChangePath is null ? null : ReadLinePriceEvidence<FrenchInvoice15PriceChangeEvidence>(priceChangePath),
                AdjustmentMeanings = adjustmentMeaningPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15AdjustmentMeaningEvidence>(adjustmentMeaningPath),
                EffectivePrices = effectivePricePath is null ? null : ReadLinePriceEvidence<FrenchInvoice15EffectivePriceEvidence>(effectivePricePath),
                TypedPriceVat = typedPriceVatPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15TypedPriceVatEvidence>(typedPriceVatPath),
                VatBreakdowns = vatBreakdownPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatBreakdownEvidence>(vatBreakdownPath),
                VatInclusiveAdjustments = vatAdjustmentPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatInclusiveAdjustmentEvidence>(vatAdjustmentPath),
                VatInclusiveTotal = vatTotalPath is null ? null : ReadLinePriceEvidence<FrenchInvoice15VatInclusiveTotalEvidence>(vatTotalPath)
            };
        if (cardDatePath is not null)
        {
            var cardDate = ReadCardDateEvidence(cardDatePath);
            invoiceContext = invoiceContext! with { CardDateInputSha256 = cardDate.Hash, CardDateFormats = cardDate.Formats, CardDateYears = cardDate.Years };
        }
        var invoiceBytes = ReadInput(args[2], inputLimits.MaxBytes);
        if (invoiceContext is not null && duplicate is bool duplicateResult)
        {
            try
            {
                var lookupIdentity = FrenchInvoiceContext15.ReadIdentity(invoiceBytes);
                if (lookupIdentity is not null)
                    invoiceContext = invoiceContext with { DuplicateEvidence = new FrenchInvoice15DuplicateEvidence(
                        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(invoiceBytes)), lookupIdentity, duplicateResult) };
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
        }
        var result = validator.CheckInvoiceWithCorrectionEvidence(invoiceBytes, args[3] == "--b2c-international", listed,
            correctionEvidencePath is null ? null : ReadCorrectionEvidence(correctionEvidencePath), codeLists, chorus, buyerListed,
            context: invoiceContext, sellerInFranchise: franchise, businessContext: businessContextPath is null ? null : ReadFrenchBusinessContext(businessContextPath, invoiceBytes),
            groupGrossAmounts: groupGrossPath is null ? null : ReadGroupGross(groupGrossPath),
            noteMeanings: noteMeaningsPath is null ? null : ReadNoteMeanings(noteMeaningsPath), processedAsB2B: b2b,
            expectsLifecycleStatuses: expectsStatuses, sellerDirectoryActive: sellerSirenActive, buyerDirectoryActive: buyerSirenActive,
            deliverySirens: deliverySirensPath is null ? null : ReadGroupGross(deliverySirensPath, "Delivery SIREN"),
            requiredNoteContent: noteContentPath is null ? null : ReadRequiredNoteContent(noteContentPath), chorusBuyerSiren: chorusBuyerSiren,
            chorusDirectoryEvidence: chorusDirectoryPath is null ? null : ReadChorusDirectoryEvidence(chorusDirectoryPath),
            sellerLegalSiren: sellerLegalSiren, buyerLegalSiren: buyerLegalSiren, actualPaymentDate: actualPaymentDate);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.Outcome == "rejected" ? 2 : 3;
    }
    if (args.Length >= 4 && args[0] == "france-1.5-cdar" &&
        (args[3] is "--public-platform" or "--other-recipient"))
    {
        string? file = null, sbdh = null, sellerId = null, sellerIdsPath = null, invoiceDatesPath = null, codeListPath = null, codeListHash = null, periodsPath = null, publicKeyPath = null, signaturePath = null, manifestHash = null, schemaPath = null, schemaHash = null, reasonEvidencePath = null, transportPath = null, invoiceEvidencePath = null, parisTimePath = null, referencePath = null, platformPath = null, statusTimePath = null, transitionEvidencePath = null, transitionPolicyPath = null;
        DateOnly? schemaDate = null;
        bool? rejectedAtEmission = null, isB2g = null, timestampIsCet = null, emittedByPublicPlatform = null;
        FrenchStatusSubject? statusSubject = null;
        var largeInput = false;
        foreach (var option in args.Skip(4))
        {
            if (option.StartsWith("--file=", StringComparison.Ordinal) && file is null) file = option[7..];
            else if (option == "--large-input" && !largeInput) largeInput = true;
            else if (option.StartsWith("--sbdh=", StringComparison.Ordinal) && sbdh is null) sbdh = option[7..];
            else if (option.StartsWith("--transport-evidence=", StringComparison.Ordinal) && transportPath is null && option.Length > "--transport-evidence=".Length) transportPath = option["--transport-evidence=".Length..];
            else if (option.StartsWith("--seller-id=", StringComparison.Ordinal) && sellerId is null) sellerId = option[12..];
            else if (option.StartsWith("--seller-ids=", StringComparison.Ordinal) && sellerIdsPath is null) sellerIdsPath = option[13..];
            else if (option.StartsWith("--invoice-dates=", StringComparison.Ordinal) && invoiceDatesPath is null) invoiceDatesPath = option[16..];
            else if (option.StartsWith("--invoice-evidence=", StringComparison.Ordinal) && invoiceEvidencePath is null && option.Length > "--invoice-evidence=".Length) invoiceEvidencePath = option["--invoice-evidence=".Length..];
            else if (option.StartsWith("--paris-timestamps=", StringComparison.Ordinal) && parisTimePath is null && option.Length > "--paris-timestamps=".Length) parisTimePath = option["--paris-timestamps=".Length..];
            else if (option.StartsWith("--status-time-context=", StringComparison.Ordinal) && statusTimePath is null && option.Length > "--status-time-context=".Length) statusTimePath = option["--status-time-context=".Length..];
            else if (option.StartsWith("--transition-evidence=", StringComparison.Ordinal) && transitionEvidencePath is null && option.Length > "--transition-evidence=".Length) transitionEvidencePath = option["--transition-evidence=".Length..];
            else if (option.StartsWith("--transition-policy=", StringComparison.Ordinal) && transitionPolicyPath is null && option.Length > "--transition-policy=".Length) transitionPolicyPath = option["--transition-policy=".Length..];
            else if (option.StartsWith("--reporting-periods=", StringComparison.Ordinal) && periodsPath is null) periodsPath = option[20..];
            else if (option.StartsWith("--reason-evidence=", StringComparison.Ordinal) && reasonEvidencePath is null && option.Length > 18) reasonEvidencePath = option[18..];
            else if (option.StartsWith("--reference-context=", StringComparison.Ordinal) && referencePath is null && option.Length > "--reference-context=".Length) referencePath = option["--reference-context=".Length..];
            else if (option.StartsWith("--platform-context=", StringComparison.Ordinal) && platformPath is null && option.Length > "--platform-context=".Length) platformPath = option["--platform-context=".Length..];
            else if (option.StartsWith("--status-subject=", StringComparison.Ordinal) && statusSubject is null)
            {
                statusSubject = option[17..] switch
                {
                    "invoice" => FrenchStatusSubject.Invoice,
                    "mandatory-invoice-data" => FrenchStatusSubject.MandatoryInvoiceData,
                    "reporting-in" => FrenchStatusSubject.EReportingIn,
                    "reporting-re" => FrenchStatusSubject.EReportingRe,
                    "directory" => FrenchStatusSubject.DirectoryData,
                    "lifecycle" => FrenchStatusSubject.LifecycleMessage,
                    "transport" => FrenchStatusSubject.TransportFlow,
                    _ => null
                };
                if (statusSubject is null) return Usage();
            }
            else if (option.StartsWith("--codelists=", StringComparison.Ordinal) && codeListPath is null) codeListPath = option[12..];
            else if (option.StartsWith("--codelists-sha256=", StringComparison.Ordinal) && codeListHash is null) codeListHash = option[19..];
            else if (option.StartsWith("--schema=", StringComparison.Ordinal) && schemaPath is null && option.Length > 9) schemaPath = option[9..];
            else if (option.StartsWith("--schema-sha256=", StringComparison.Ordinal) && schemaHash is null && option.Length > 16) schemaHash = option[16..];
            else if (option.StartsWith("--schema-date=", StringComparison.Ordinal) && schemaDate is null &&
                     DateOnly.TryParseExact(option["--schema-date=".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedSchemaDate)) schemaDate = parsedSchemaDate;
            else if (option.StartsWith("--public-key=", StringComparison.Ordinal) && publicKeyPath is null) publicKeyPath = option["--public-key=".Length..];
            else if (option.StartsWith("--signature=", StringComparison.Ordinal) && signaturePath is null) signaturePath = option["--signature=".Length..];
            else if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && manifestHash is null && option.Length > "--manifest-sha256=".Length) manifestHash = option["--manifest-sha256=".Length..];
            else if (option is "--status-time-cet" or "--status-time-not-cet")
            {
                if (timestampIsCet is not null) return Usage();
                timestampIsCet = option == "--status-time-cet";
            }
            else if (option is "--b2g" or "--not-b2g")
            {
                if (isB2g is not null) return Usage();
                isB2g = option == "--b2g";
            }
            else if (option is "--rejected-emission" or "--rejected-reception")
            {
                if (rejectedAtEmission is not null) return Usage();
                rejectedAtEmission = option == "--rejected-emission";
            }
            else if (option is "--timestamp-cet" or "--timestamp-not-cet")
            {
                if (timestampIsCet is not null) return Usage();
                timestampIsCet = option == "--timestamp-cet";
            }
            else if (option is "--sender-public-platform" or "--sender-not-public-platform")
            {
                if (emittedByPublicPlatform is not null) return Usage();
                emittedByPublicPlatform = option == "--sender-public-platform";
            }
            else return Usage();
        }
        if ((transitionEvidencePath is null) != (transitionPolicyPath is null) || (codeListPath is null) != (codeListHash is null) || (publicKeyPath is null) != (signaturePath is null) || (schemaPath is null) != (schemaHash is null) || (schemaDate is not null && schemaPath is null) || (rejectedAtEmission is not null && codeListPath is null) || (sellerId is not null && sellerIdsPath is not null) || (transportPath is not null && (file is not null || sbdh is not null)) || (invoiceEvidencePath is not null && (invoiceDatesPath is not null || sellerId is not null || sellerIdsPath is not null)) || ((referencePath is not null || platformPath is not null) && statusSubject is null)) return Usage();
        var codeLists = codeListPath is null ? null : French15CodeLists.Load(ReadInput(codeListPath), codeListHash!);
        var limits = largeInput ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var validator = new French15CompositeValidator(LoadFrenchPackage(args[1], publicKeyPath, signaturePath, manifestHash), null, limits);
        var periods = periodsPath is null ? null : ReadReportingPeriods(periodsPath);
        var xml = ReadInput(args[2], limits.MaxBytes);
        var dates = invoiceDatesPath is null ? null : ReadInvoiceDates(invoiceDatesPath);
        var sellers = sellerIdsPath is null ? null : ReadGroupGross(sellerIdsPath, "Invoice seller");
        var transportEvidence = transportPath is null ? null : ReadCdarTransportEvidence(transportPath);
        var invoiceEvidence = invoiceEvidencePath is null ? null : ReadCdarInvoiceEvidence(invoiceEvidencePath);
        var parisEvidence = parisTimePath is null ? null : ReadCdarParisEvidence(parisTimePath);
        var schema = schemaPath is null ? null : FrenchExchangeSchemaValidator.Load(schemaPath, ReadInput(Path.Combine(schemaPath, "schema-definition.json")), schemaHash!);
        if (schemaDate is DateOnly selectedSchemaDate) schema = schema!.WithAssessmentDate(selectedSchemaDate);
        var reasonEvidence = reasonEvidencePath is null ? null : ReadCdarReasonEvidence(reasonEvidencePath);
        var referenceContext = referencePath is null ? null : ReadCdarReferenceContext(referencePath);
        var platformContext = platformPath is null ? null : ReadCdarPlatformContext(platformPath);
        var statusTime = statusTimePath is null ? null : ReadFrenchExternalEvidence<FrenchCdarStatusTime15Evidence>(statusTimePath);
        var result = schema is null
            ? validator.CheckCdarWithStatusTime(xml, args[3] == "--public-platform", referenceContext, platformContext, statusTime, reasonEvidence, timestampIsCet, file, sbdh, sellerId, codeLists, rejectedAtEmission, dates, sellers, periods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisEvidence)
            : validator.CheckCdarWithSchemaAndStatusTime(xml, args[3] == "--public-platform", schema, referenceContext, platformContext, statusTime, reasonEvidence, timestampIsCet, file, sbdh, sellerId, codeLists, rejectedAtEmission, dates, sellers, periods, isB2g, statusSubject, emittedByPublicPlatform, transportEvidence, invoiceEvidence, parisEvidence);
        if (transitionEvidencePath is not null)
        {
            var transitionEvidence = JsonSerializer.Deserialize<FrenchCdarTransitionEvidence15>(ReadCdarContextJson(transitionEvidencePath), CdarContextOptions())
                ?? throw new InvalidDataException("Missing CDAR transition evidence.");
            var transitionPolicy = JsonSerializer.Deserialize<FrenchCdarTransitionPolicy15>(ReadCdarContextJson(transitionPolicyPath!), CdarContextOptions())
                ?? throw new InvalidDataException("Missing CDAR transition policy.");
            result = FrenchCdar15Transitions.Apply(result, xml, statusSubject, transitionEvidence, transitionPolicy, limits);
        }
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
    if ((args.Length is >= 2 and <= 4) && args[0] == "france-bidirectional-1.5-view")
    {
        string? grossPath = null;
        var large = false;
        foreach (var option in args.Skip(2))
        {
            if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && grossPath is null) grossPath = option[14..];
            else if (option == "--large-input" && !large) large = true;
            else return Usage();
        }
        var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var xml = ReadInput(args[1], limits.MaxBytes);
        var (selfBilled, inverse) = grossPath is null
            ? FrenchBidirectional15CiiReader.Read(xml, limits)
            : FrenchBidirectional15UblReader.Read(xml, ReadGroupGross(grossPath), limits);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", SelfBilled = selfBilled, Inverse = inverse }));
        return 0;
    }
    if ((args.Length is >= 2 and <= 4) && args[0] == "france-multiseller-1.5-view")
    {
        string? grossPath = null;
        var large = false;
        foreach (var option in args.Skip(2))
        {
            if (option.StartsWith("--group-gross=", StringComparison.Ordinal) && grossPath is null) grossPath = option[14..];
            else if (option == "--large-input" && !large) large = true;
            else return Usage();
        }
        var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var xml = ReadInput(args[1], limits.MaxBytes);
        var views = grossPath is null
            ? FrenchBidirectional15CiiReader.ReadMultiSeller(xml, limits)
            : FrenchBidirectional15UblReader.ReadMultiSeller(xml, ReadGroupGross(grossPath), limits);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "structured-intermediate-views", Views = views }));
        return 0;
    }
    if ((args.Length is 2 or 3) && args[0] == "france-invoice-1.5-correction")
    {
        if (args.Length == 3 && (!args[2].StartsWith("--evidence=", StringComparison.Ordinal) || args[2].Length == "--evidence=".Length)) return Usage();
        var input = ReadInput(args[1]);
        var evidence = args.Length == 3 ? ReadCorrectionEvidence(args[2]["--evidence=".Length..]) : null;
        var result = FrenchCorrection15Supplement.Check(input, evidence);
        var hasAmountEvidence = evidence is not null && (evidence.AmountEvidence is not null || evidence.AdditionalAmountEvidence is null || evidence.AdditionalAmountEvidence.Count > 0);
        var amounts = hasAmountEvidence ? FrenchCorrection15Supplement.CheckAmountEvidence(input, evidence!) : null;
        var issues = result.Issues.Concat(amounts?.Issues ?? []).ToArray();
        var complete = result.Complete && (amounts?.Complete ?? true);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "selected-correction-cases", Complete = complete, Issues = issues }));
        return issues.Any(i => i.Severity == "error") ? 2 : !complete ? 3 : 0;
    }
    if (args.Length == 2 && (args[0] is "france-invoice-1.5-identity" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-cardinality" or "france-invoice-1.5-payable" or "france-invoice-1.5-extended-totals" or "france-invoice-1.5-group-totals" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-group-structure"))
    {
        var xml = ReadInput(args[1]);
        var result = args[0] switch
        {
            "france-invoice-1.5-identity" => FrenchInvoice15IdentitySupplement.Check(xml),
            "france-invoice-1.5-dates" => FrenchInvoice15DateSupplement.Check(xml),
            "france-invoice-1.5-text-limits" => FrenchInvoice15TextLimits.Check(xml),
            "france-invoice-1.5-cardinality" => FrenchInvoice15CardinalitySupplement.Check(xml),
            "france-invoice-1.5-payable" => FrenchInvoice15PayableSupplement.Check(xml),
            "france-invoice-1.5-extended-totals" => FrenchExtendedLineTotals15Supplement.Check(xml),
            "france-invoice-1.5-group-totals" => FrenchExtendedGroupTotals15Supplement.Check(xml),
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
    if (args.Length >= 3 && args[0] == "france-chorus-pro-1.5-check" &&
        (args[2] is "--directory-listed" or "--directory-not-listed" or "--directory-unknown"))
    {
        bool? listed = args[2] switch { "--directory-listed" => true, "--directory-not-listed" => false, _ => null };
        string? buyerSiren = null;
        FrenchChorusDirectoryEvidence? directoryEvidence = null;
        var large = false;
        foreach (var option in args.Skip(3))
        {
            if (option == "--large-input" && !large) large = true;
            else if (option.StartsWith("--buyer-siren=", StringComparison.Ordinal) && buyerSiren is null)
                buyerSiren = option["--buyer-siren=".Length..];
            else if (option.StartsWith("--directory-evidence=", StringComparison.Ordinal) && directoryEvidence is null)
                directoryEvidence = JsonSerializer.Deserialize<FrenchChorusDirectoryEvidence>(
                    ReadCdarContextJson(option["--directory-evidence=".Length..]), CdarContextOptions())
                    ?? throw new InvalidDataException("Missing Chorus directory evidence.");
            else return Usage();
        }
        var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var result = FrenchChorusPro15Supplement.Check(ReadInput(args[1], limits.MaxBytes), listed, buyerSiren, directoryEvidence, limits);
        Console.WriteLine(JsonSerializer.Serialize(new { scope = "supplemental-rules-only", result.Complete, result.Issues }));
        return result.Issues.Any(i => i.Severity == "error" && i.Rule == "BR-FR-CPRO-19") ? 2 :
            !result.Complete ? 3 : result.Issues.Any(i => i.Severity == "error") ? 2 : 0;
    }
    if (args.Length == 3 && args[0] == "rules-init-state")
    {
        FileRuleActivationState.Initialize(Path.GetFullPath(args[2]), args[1]);
        Console.WriteLine("Rule activation state initialized.");
        return 0;
    }
    if (args.Length == 2 && args[0] == "edifact-eancom-check")
    {
        var data = ReadInput(args[1]);
        var raw = EdifactRaw.Read(data);
        var result = raw.Message?.MessageType == "ORDERS" ? EdifactOrders.ValidateEancom(data) : EdifactInvoic.ValidateEancom(data);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.SubsetMatches ? 3 : 2;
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
        if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues })); return 2; }
        await WriteOutputAsync(args[3], result.Data!);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues }));
        return 0;
    }
    if (args.Length is 4 or 5 && args[0] == "edifact-from-xml")
    {
        if (args.Length == 5 && args[4] != "--allow-lossy") return Usage();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter<EdifactDirectory>());
        var envelope = JsonSerializer.Deserialize<EdifactEnvelope>(ReadInput(args[2]), options) ?? throw new InvalidDataException("Missing envelope.");
        var result = EdifactConversion.FromXml(ReadInput(args[1]), envelope, args.Length == 5);
        if (!result.Succeeded) { Console.Error.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues })); return 2; }
        await WriteOutputAsync(args[3], result.Data!);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Losses, result.MissingFields, result.Issues }));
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

    if ((args.Length == 2 || args.Length == 3 && args[2] == "--large-input") && args[0] == "inspect")
    {
        var large = args.Length == 3;
        var result = large ? InvoiceXml.Read(ReadInput(args[1], XmlInputLimits.HardMaxBytes), FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits)
            : InvoiceXml.Read(ReadInput(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result.Document is null ? 2 : 0;
    }

    if (args.Length is >= 4 and <= 6 && args[0] == "convert")
    {
        if (!Enum.GetNames<InvoiceSyntax>().Contains(args[1], StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<InvoiceSyntax>(args[1], ignoreCase: true, out var syntax))
            return Usage();
        var options = args.Skip(4).ToArray();
        if (options.Any(option => option is not ("--allow-lossy" or "--large-input")) || options.Distinct(StringComparer.Ordinal).Count() != options.Length)
            return Usage();
        var allowLossy = options.Contains("--allow-lossy", StringComparer.Ordinal);
        var large = options.Contains("--large-input", StringComparer.Ordinal);
        var converted = large ? EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2], XmlInputLimits.HardMaxBytes), syntax, allowLossy, FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits)
            : EInvoice.SDK.Invoices.InvoiceConverter.Convert(ReadInput(args[2]), syntax, allowLossy);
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

    if (args.Length == 8 && args[0] == "kosit" && args[3] == "-s" && args[5] == "-o")
    {
        var directory = Path.GetFullPath(args[6]);
        Directory.CreateDirectory(directory);
        var engine = new EInvoice.KoSIT.KositValidator(args[1], args[2], args[4], directory);
        try
        {
            var assessment = await engine.ValidateAsync(ReadInput(args[7], 8_000_000));
            var prefix = Path.Combine(directory, Path.GetFileNameWithoutExtension(args[7]) + "-report");
            await WriteOutputAsync(prefix + ".xml", assessment.Xml, privateFile: true, overwrite: false);
            await WriteOutputAsync(prefix + ".html", System.Text.Encoding.UTF8.GetBytes(assessment.Html), privateFile: true, overwrite: false);
            Console.WriteLine(JsonSerializer.Serialize(new { assessment.Scenario, assessment.Accepted }));
            return assessment.Accepted ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or
            System.Xml.XmlException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
            return 3;
        }
    }

    if (args.Length is 3 or 7 && args[0] == "repair")
    {
        if (CliSharedRules.ActivationConfigured()) throw new InvalidDataException("Use the activated HTTP service for repair.");
        var package = LoadOfflinePackage(args[1]);
        var sdk = new EInvoiceSdk(package.Registry);
        var module = new EInvoice.Repair.InvoiceRepair(package.Version, package.ManifestSha256,
            (bytes, _) => Task.FromResult(sdk.Validate(bytes, package.Version)));
        var apply = args.Length == 7;
        var result = await module.RunAsync(ReadInput(args[2], 8_000_000), apply ? args[5].Split(',') : [],
            apply ? args[3] : null, apply ? args[4] : null);
        Console.WriteLine(JsonSerializer.Serialize(new { result.Plan, result.Validation }));
        if (!apply) return 0;
        if (result.Xml == null) return result.Validation.Outcome == "incomplete" ? 3 : 2;
        await using var targetFile = File.Open(args[6], FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await targetFile.WriteAsync(result.Xml);
        return 0;
    }

    if (args.Length is 5 or 9 && args[0] == "compare-portfolio")
    {
        static int Number(string value) => int.Parse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture);
        var parallelism = args.Length == 9 ? Number(args[5]) : 1;
        var thresholds = args.Length == 9
            ? new PortfolioLimits(Number(args[6]), Number(args[7]), Number(args[8])) : new PortfolioLimits();
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            var packages = new RuleUpdateComparison(args[1], args[2]);
            var portfolio = new RulePortfolio(packages);
            var paths = File.ReadLines(args[3]).Where(line => !string.IsNullOrWhiteSpace(line));
            var rows = portfolio.CompareAsync(paths, args[4], parallelism, stop.Token);
            return await PortfolioReport.ExportAsync(rows, args[4], packages, thresholds, args, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 3; }
        finally { Console.CancelKeyPress -= handler; }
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

    if (args.Length >= 4 && args[0] == "validate")
    {
        var large = false;
        bool explainAmounts = false;
        string? language = null;
        string? trustedHash = null;
        foreach (var option in args.Skip(4))
        {
            if (option == "--explain-amounts" && !explainAmounts) explainAmounts = true;
            else if (language is null && option is "--language=de" or "--language=en") language = option[11..];
            else if (option == "--large-input" && !large) large = true;
            else if (option.StartsWith("--manifest-sha256=", StringComparison.Ordinal) && trustedHash is null && option.Length > "--manifest-sha256=".Length)
                trustedHash = option["--manifest-sha256=".Length..];
            else return Usage();
        }
        var limits = large ? new XmlInputLimits(100_000_000, 100_000_000) : new XmlInputLimits();
        var registry = trustedHash is null ? PortableRulePackage.Load(args[1]) : PortableRulePackage.LoadWithTrustedManifestHash(args[1], trustedHash).Registry;
        var sdk = new EInvoiceSdk(registry, new Validator(new SaxonSchematron(40_000_000, limits), null, limits));
        var invoice = ReadInput(args[3], limits.MaxBytes);
        var result = sdk.Validate(invoice, args[2]);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.Complete,
            result.IsValid,
            outcome = Outcome(result),
            result.Issues,
            guidance = DiagnosticGuidance.Report(result, language ?? "en"),
            calculations = explainAmounts ? InvoiceXml.ExplainCalculations(invoice, result) : null
        }, new JsonSerializerOptions { WriteIndented = true }));
        return ValidationExit(result);
    }

    return IsIssuanceCommand(args) ? IssuanceUsage() : Usage();
}
catch (CliOfflineUsageException)
{
    return IsIssuanceCommand(args) ? IssuanceUsage() : Usage();
}
catch (Exception ex) when (args.Length > 0 && args[0] == "france-reporting-1.5-create" &&
    ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or CryptographicException or
        JsonException or System.Xml.XmlException or System.Xml.Schema.XmlSchemaException or InvalidOperationException or OverflowException)
{
    Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
    Console.Error.WriteLine(ex.Message);
    return 3;
}
catch (EInvoice.SDK.Persistence.IdempotencyConflictException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "rejected", error = "idempotency-conflict" }));
    return 2;
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is CryptographicException || ex is JsonException || ex is System.Xml.XmlException || ex is System.Xml.Schema.XmlSchemaException || (args.Length > 0 && (args[0] is "issue-xml" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or "issue-xml-batch" or "compare-pdf" or "extract-pdf" or "render-html" or "provision-offline" or "offline" or "doctor") && (ex is InvalidOperationException or OverflowException or NullReferenceException or OperationCanceledException)))
{
    if (args.Length > 0 && (args[0] is "issue-xml" or "issue-pdf" or "issue-existing-pdf" or "embed-pdf" or "issue-xml-batch" or "compare-pdf" or "extract-pdf" or "render-html" or "provision-offline" or "offline" or "doctor"))
    {
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name, message = ex.Message }));
        return 3;
    }
    if (args.Length > 0 && (args[0] is "france-1.4-invoice" or "france-cdar-1.4" or "validate" or "validate-signed" or "compare-rules" or "compare-portfolio" or "france-cdar-1.5-check" or "france-cdar-reporting-periods" or "france-reporting-1.5-check" or "france-reporting-1.4-transmission-check" or "france-reporting-1.4-package" or "france-transaction-reporting-1.5-check" or "france-transaction-reporting-1.5-composite" or "france-payment-reporting-1.5-check" or "france-payment-reporting-1.5-composite" or "france-bidirectional-1.5-view" or "france-multiseller-1.5-view" or "france-invoice-1.5-amounts" or "france-invoice-1.5-identity" or "france-invoice-1.5-identity-key" or "france-invoice-1.5-extensions" or "france-invoice-1.5-dates" or "france-invoice-1.5-notes" or "france-invoice-1.5-text-limits" or "france-invoice-1.5-cardinality" or "france-invoice-1.5-payable" or "france-invoice-1.5-extended-totals" or "france-invoice-1.5-group-totals" or "france-invoice-1.5-credit-reference" or "france-invoice-1.5-correction" or "france-invoice-1.5-group-structure" or "france-invoice-1.5-check" or "france-multiseller-1.5-check" or "france-chorus-pro-1.5-check" or "france-1.5-invoice" or "france-1.5-cdar" or "france-schema-check" or "france-codelist-check" or "france-invoice-to-report-1.5" or "france-grouped-invoice-to-report-1.5"))
    {
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
        Console.Error.WriteLine(ex.Message);
        return 3;
    }
    Console.Error.WriteLine(ex.Message);
    return 2;
}
