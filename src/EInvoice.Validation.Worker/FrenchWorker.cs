using System.Text.Json;
using System.Text.Json.Serialization;
using EInvoice.SDK.France;
using EInvoice.Validation;

internal static class FrenchWorker
{
    private sealed record Payload(DateOnly? ControlDate, DateOnly? SchemaDate, JsonElement Context);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 32,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static Result Execute(ValidationWorkerRequest request, LoadedRulePackage package, byte[] xml, XmlInputLimits limits, Validator validator)
    {
        if (Environment.GetEnvironmentVariable("EINVOICE_WORKER_RULE_TRUST_REQUIRED") != "true" || !package.IsAuthenticatedSnapshot ||
            request.FrenchContext is null || request.FrenchContext.Length > 10924 ||
            request.ExpectedFrenchAssemblyId != typeof(FrenchCdar15EntryPoint).Assembly.ManifestModule.ModuleVersionId.ToString("D"))
            throw new InvalidDataException("French jobs require authenticated rules and bounded context.");
        var contextBytes = Convert.FromBase64String(request.FrenchContext);
        if (contextBytes.Length > 8192) throw new InvalidDataException("French context exceeds its byte limit.");
        var payload = JsonSerializer.Deserialize<Payload>(contextBytes, Options) ?? throw new InvalidDataException("Missing French context.");
        if (payload.Context.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Missing context object.");
        foreach (var property in payload.Context.EnumerateObject())
            if (property.Name.Equals("schema", StringComparison.OrdinalIgnoreCase) || property.Name.Equals("codeLists", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("inputLimits", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Artifact and resource configuration is host-controlled.");
        var artifacts = request.FrenchArtifacts;
        French15CodeLists? lists = null;
        if (artifacts?.CodeListPath is not null)
            lists = French15CodeLists.Load(ReadBounded(Resolve(request.PackageRoot, artifacts.CodeListPath), 16_000_000), artifacts.CodeListSha256!);
        var schemaDir = request.FrenchOperation is "cdar" or "invoice" ? artifacts?.CdarSchemaDirectory : artifacts?.ReportingSchemaDirectory;
        var schemaHash = request.FrenchOperation is "cdar" or "invoice" ? artifacts?.CdarSchemaSha256 : artifacts?.ReportingSchemaSha256;
        FrenchExchangeSchemaValidator? schema = null;
        if (schemaDir is not null)
        {
            var directory = Resolve(request.PackageRoot, schemaDir);
            schema = FrenchExchangeSchemaValidator.Load(directory, ReadBounded(Path.Combine(directory, "schema-definition.json"), 4_000_000), schemaHash!);
            if (payload.SchemaDate is { } date) schema = schema.WithAssessmentDate(date);
        }
        else if (payload.SchemaDate is not null) throw new InvalidDataException("Schema assessment date requires a configured schema.");
        object result;
        IReadOnlyList<Issue> issues;
        switch (request.FrenchOperation)
        {
            case "invoice":
                if (!FrenchInvoice15ApiContext.HasUnambiguousEvidenceJson(payload.Context)) throw new InvalidDataException("Invalid invoice evidence positions.");
                var invoice = payload.Context.Deserialize<FrenchInvoice15ApiContext>(Options) ?? throw new InvalidDataException("Invalid invoice context.");
                var invoiceValidator = new French15CompositeValidator(package, validator, limits, schema);
                var checkedInvoice = invoiceValidator.CheckInvoiceWithCorrectionEvidence(xml, invoice.ProcessedAsB2CInternational,
                    invoice.SellerSirenListedInDirectory, invoice.CorrectionEvidence, lists, invoice.AddressedToChorusPro,
                    invoice.BuyerEndpointListedInDirectory, invoice.InvoiceContext, invoice.SellerInFranchise, invoice.BusinessContext,
                    invoice.GroupGrossAmounts, invoice.NoteMeanings, invoice.ProcessedAsB2B, invoice.ExpectsLifecycleStatuses,
                    invoice.SellerDirectoryActive, invoice.BuyerDirectoryActive, invoice.DeliverySirens, invoice.RequiredNoteContent,
                    invoice.ChorusBuyerSiren, invoice.ChorusDirectoryEvidence, invoice.SellerLegalSiren, invoice.BuyerLegalSiren, invoice.ActualPaymentDate);
                result = checkedInvoice; issues = checkedInvoice.Issues; break;
            case "cdar":
                var cdar = payload.Context.Deserialize<FrenchCdar15Context>(Options) ?? throw new InvalidDataException("Invalid CDAR context.");
                var checkedCdar = FrenchCdar15EntryPoint.Check(new French15CompositeValidator(package, validator, limits), xml, cdar with { Schema = schema, CodeLists = lists });
                result = checkedCdar; issues = checkedCdar.Issues; break;
            case "transaction-reporting":
                if (payload.ControlDate is null) throw new InvalidDataException("Control date required.");
                var transaction = payload.Context.Deserialize<FrenchTransactionReporting15Context>(Options) ?? throw new InvalidDataException("Invalid reporting context.");
                var checkedTransaction = FrenchReporting15EntryPoints.CheckTransaction(xml, payload.ControlDate.Value, transaction with { Schema = schema, CodeLists = lists, InputLimits = limits });
                result = checkedTransaction; issues = checkedTransaction.Issues; break;
            case "payment-reporting":
                if (payload.ControlDate is null) throw new InvalidDataException("Control date required.");
                var payment = payload.Context.Deserialize<FrenchPaymentReporting15Context>(Options) ?? throw new InvalidDataException("Invalid reporting context.");
                var checkedPayment = FrenchReporting15EntryPoints.CheckPayment(xml, payload.ControlDate.Value, payment with { Schema = schema, CodeLists = lists, InputLimits = limits });
                result = checkedPayment; issues = checkedPayment.Issues; break;
            default: throw new InvalidDataException("Unsupported French operation.");
        }
        return new Result(issues, false) { SupplementaryResult = JsonSerializer.SerializeToElement(result, result.GetType(), Options) };
    }

    private static string Resolve(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException("Artifact path must be relative.");
        var path = Path.GetFullPath(relative, root);
        var back = Path.GetRelativePath(root, path);
        if (back == ".." || back.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(back))
            throw new InvalidDataException("Artifact path escapes package root.");
        return path;
    }

    private static byte[] ReadBounded(string path, int maximum)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 || stream.Length > maximum) throw new InvalidDataException("Artifact descriptor exceeds limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Artifact descriptor changed while reading.");
        return bytes;
    }
}
