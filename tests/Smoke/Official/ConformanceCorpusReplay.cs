// Replays verified conformance fixtures through the selected rule package.

using System.Security.Cryptography;
using System.Text.Json;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class ConformanceCorpusReplay
{
    internal static void Run(string packageRoot, string version, string corpusRoot)
    {
        var registry = PortableRulePackage.Load(packageRoot);
        var validator = new Validator(SaxonSchematron.ForVerifiedBatch());
        using var corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(corpusRoot, "manifest.json")));
        var cache = new Dictionary<string, (Result? Result, ProfileIdentity? Identity, string? ErrorType)>(StringComparer.Ordinal);
        var schemaFirst = new SchemaFirstRuleProbe(packageRoot);
        var positiveTrace = new PositiveRuleTrace(packageRoot);
        var results = new List<object>();
        var boundaryCases = new List<object>();
        int failures = 0;
        foreach (var profile in corpus.RootElement.GetProperty("profiles").EnumerateArray())
        {
            var label = profile.GetProperty("profile").GetString();
            var identity = profile.GetProperty("document_identifier").GetString();
            var syntax = profile.GetProperty("syntax").GetString();
            cache.Clear();
            var reusable = new Dictionary<string, (byte[] Bytes, Result Result, ProfileIdentity Identity)>(StringComparer.Ordinal);
            var expectedProfileSyntax = syntax switch
            {
                "invoice" => InvoiceSyntax.UblInvoice,
                "creditnote" => InvoiceSyntax.UblCreditNote,
                "cii" => InvoiceSyntax.CrossIndustryInvoice,
                _ => throw new InvalidDataException("Unknown corpus syntax")
            };
            var extra = Environment.GetEnvironmentVariable("RULE_CORPUS_POSITIVE_POOL");
            if (!string.IsNullOrEmpty(extra) && Directory.Exists(extra))
                foreach (var file in Directory.EnumerateFiles(extra, "*.xml", SearchOption.AllDirectories))
                {
                    if (new FileInfo(file).Length > 40_000_000)
                        throw new InvalidDataException("Oversized reference fixture");
                    var bytes = File.ReadAllBytes(file);
                    var detected = ProfileDetection.Detect(bytes).Identity;
                    if (detected?.Syntax != expectedProfileSyntax || detected.SpecificationId != identity)
                        continue;
                    var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    if (reusable.ContainsKey(hash))
                        continue;
                    var validated = registry.Validate(bytes, version, validator);
                    if (validated.Complete && validated.IsValid)
                        reusable.Add(hash, (bytes, validated, detected));
                }
            foreach (var candidateRule in profile.GetProperty("rules").EnumerateArray())
                foreach (var item in candidateRule.GetProperty("positive").EnumerateArray())
                {
                    var relative = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing corpus path");
                    var parts = relative.Split('/');
                    if (parts.Length != 2 || parts[0] != "xml" || Path.GetFileName(parts[1]) != parts[1] || !parts[1].EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unsafe corpus path");
                    var hash = item.GetProperty("sha256").GetString() ?? throw new InvalidDataException("Missing corpus hash");
                    if (cache.ContainsKey(hash))
                        continue;
                    var bytes = File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1]));
                    if (Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() != hash)
                        throw new InvalidDataException("Corpus hash mismatch: " + relative);
                    var detected = ProfileDetection.Detect(bytes).Identity;
                    try
                    {
                        var result = registry.Validate(bytes, version, validator);
                        cache.Add(hash, (result, detected, null));
                        if (result.Complete && result.IsValid && detected?.Syntax == expectedProfileSyntax && detected.SpecificationId == identity)
                            reusable.TryAdd(hash, (bytes, result, detected));
                    }
                    catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { cache.Add(hash, (null, detected, ex.GetType().FullName)); }
                }
            if (reusable.Count > 0)
            {
                var seed = reusable.OrderBy(pair => pair.Key, StringComparer.Ordinal).First();
                boundaryCases.Add(RuleBoundaryCases.Observe(label!, version, seed.Key, seed.Value.Bytes,
                    xml => registry.Validate(xml, version, validator)));
            }
            foreach (var rule in profile.GetProperty("rules").EnumerateArray())
            {
                var id = rule.GetProperty("id").GetString();
                var status = rule.GetProperty("status").GetString();
                if (status == "unreachable_by_schema" && label == "zugferd-basic-wl" && id is ("BR-CO-03" or "BR-DEC-17"))
                {
                    using var proofFile = JsonDocument.Parse(File.ReadAllText(Path.Combine("docs", "validation", "inventories", "zugferd-basic-wl-business-xsd-exclusions.json")));
                    var proofs = proofFile.RootElement.GetProperty("cases").EnumerateArray().Where(p => p.GetProperty("profile").GetString() == label && p.GetProperty("rule").GetString() == id).ToArray();
                    using var package = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "manifest.json")));
                    bool verified = proofs.Length == 1 && ZugferdCases.BasicWlSchemaExclusion(package.RootElement, Path.GetFullPath(packageRoot), proofs[0], id!);
                    if (!verified)
                        failures++;
                    results.Add(new
                    {
                        profile = label,
                        rule = id,
                        status,
                        matched = verified ? (bool?)null : false,
                        sourceProofVerified = verified
                    });
                    continue;
                }
                if (status == "unreachable_by_schema" && label is ("zugferd-basic" or "zugferd-comfort") && id is ("BR-AF-08" or "BR-AG-08"))
                {
                    using var proofFile = JsonDocument.Parse(File.ReadAllText(Path.Combine("docs", "validation", "inventories", "zugferd-af-ag-08-xsd-exclusions.json")));
                    var proofs = proofFile.RootElement.GetProperty("cases").EnumerateArray().Where(p => p.GetProperty("profile").GetString() == label && p.GetProperty("rule").GetString() == id).ToArray();
                    using var package = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "manifest.json")));
                    bool verified = proofs.Length == 1 && ZugferdCases.EmptyFerdTaxRatePath(package.RootElement, Path.GetFullPath(packageRoot), proofs[0], id!);
                    if (!verified)
                        failures++;
                    results.Add(new
                    {
                        profile = label,
                        rule = id,
                        status,
                        matched = verified ? (bool?)null : false,
                        sourceProofVerified = verified
                    });
                    continue;
                }
                if (status is "not_applicable_to_syntax" or "not_applicable_to_profile" or "unreachable_as_source_failure" or "unreachable_by_schema")
                {
                    results.Add(new
                    {
                        profile = label,
                        rule = id,
                        status,
                        matched = (bool?)null
                    });
                    continue;
                }
                bool positive = false, negative = false;
                object? reusedPositive = null;
                object? partialNegative = null;
                object? constrainedPositive = null;
                object? cvdPositive = null;
                object? cvdNegative = null;
                object? positiveEvidence = null;
                object? negativeEvidence = null;
                var positiveProcesses = new HashSet<string?>(StringComparer.Ordinal);
                var observed = new List<object>();
                foreach (var field in new[] { "positive", "negative" })
                foreach (var item in rule.GetProperty(field).EnumerateArray())
                {
                    var relative = item.GetProperty("path").GetString() ?? throw new InvalidDataException("Missing corpus path");
                    var parts = relative.Split('/');
                    if (parts.Length != 2 || parts[0] != "xml" || Path.GetFileName(parts[1]) != parts[1] || !parts[1].EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unsafe corpus path");
                    var expectedHash = item.GetProperty("sha256").GetString() ?? throw new InvalidDataException("Missing corpus hash");
                    if (!cache.TryGetValue(expectedHash, out var record))
                    {
                        var bytes = File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1]));
                        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                        if (hash != expectedHash)
                            throw new InvalidDataException("Corpus hash mismatch: " + relative);
                        var detected = ProfileDetection.Detect(bytes).Identity;
                        try
                        {
                            record = (registry.Validate(bytes, version, validator), detected, null);
                        }
                        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { record = (null, detected, ex.GetType().FullName); }
                        cache.Add(expectedHash, record);
                    }
                    var actual = record.Result;
                    var detectedIdentity = record.Identity;
                    if (field == "positive" && detectedIdentity?.Syntax == expectedProfileSyntax && detectedIdentity.SpecificationId == identity)
                        positiveProcesses.Add(detectedIdentity.ProcessId);
                    if (actual is null)
                    {
                        observed.Add(new
                        {
                            field,
                            sha256 = expectedHash,
                            Complete = false,
                            IsValid = false,
                            profile = detectedIdentity?.SpecificationId,
                            errorType = record.ErrorType
                        });
                        continue;
                    }
                    observed.Add(new
                    {
                        field,
                        sha256 = expectedHash,
                        actual.Complete,
                        actual.IsValid,
                        profile = detectedIdentity?.SpecificationId,
                        diagnostics = actual.Issues.Take(6).Select(i => new { i.Stage, i.Rule, i.Severity, i.Line }).ToArray()
                    });
                    var expectedSyntax = syntax switch
                    {
                        "invoice" => InvoiceSyntax.UblInvoice,
                        "creditnote" => InvoiceSyntax.UblCreditNote,
                        "cii" => InvoiceSyntax.CrossIndustryInvoice,
                        _ => throw new InvalidDataException("Unknown corpus syntax")
                    };
                    if (field == "negative" && !actual.Complete && !actual.IsValid && id is ("CII-SR-439" or "CII-SR-441") &&
                       detectedIdentity?.Syntax == expectedSyntax && detectedIdentity.SpecificationId == identity &&
                       item.TryGetProperty("severity", out var partialSeverity) && partialSeverity.ValueKind == JsonValueKind.String)
                    {
                        var hit = actual.Issues.FirstOrDefault(i => i.Stage == "schematron" && i.Rule == id && i.Severity == partialSeverity.GetString() && i.StylesheetIndex.HasValue);
                        var later = hit is null ? null : actual.Issues.FirstOrDefault(i => i.Stage == "schematron" && i.Rule is null && i.Severity == "error" && i.StylesheetIndex > hit.StylesheetIndex);
                        if (hit is not null && later is not null)
                        {
                            negative = true;
                            partialNegative = new
                            {
                                kind = "completed-stylesheet-before-later-error",
                                sha256 = expectedHash,
                                rule = id,
                                severity = hit.Severity,
                                stylesheetIndex = hit.StylesheetIndex,
                                laterErrorStylesheetIndex = later.StylesheetIndex,
                                complete = false
                            };
                        }
                    }
                    if (field == "negative" && !negative && !actual.Complete && !actual.IsValid && SyntaxPatternProbe.Supports(id) &&
                        detectedIdentity?.Syntax == expectedSyntax && detectedIdentity.SpecificationId == identity &&
                        item.TryGetProperty("severity", out var patternSeverity) && patternSeverity.GetString() is string requiredSeverity)
                    {
                        try
                        {
                            partialNegative = schemaFirst.ObserveSyntaxPattern(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])),
                                 expectedHash, identity!, expectedSyntax, detectedIdentity.ProcessId, id!, requiredSeverity);
                            negative = partialNegative is not null;
                            if (negative)
                                negativeEvidence = partialNegative;
                        }
                        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
                        {
                            observed.Add(new
                            {
                                field,
                                sha256 = expectedHash,
                                syntaxPatternError = e.GetType().FullName,
                                detail = e.Message
                            });
                        }
                    }
                    if (field == "negative" && !actual.Complete && label == "zugferd-extended" && id == "FX-SCH-A-000042" && detectedIdentity?.Syntax == expectedSyntax &&
                        detectedIdentity.SpecificationId == identity && item.TryGetProperty("expected_stage", out var runtimeStage) &&
                        runtimeStage.GetString() == "upstream-schematron-error" && item.GetProperty("severity").GetString() is string runtimeSeverity &&
                        actual.Issues.Any(i => i.Stage == "schematron" && i.Rule is null && i.Severity == "error"))
                        if (schemaFirst.MatchesWithEvidence(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])), identity!, id, runtimeSeverity, actual, out var runtimeEvidence, expectedStage: "schematron"))
                        {
                            negative = true;
                            negativeEvidence = new
                            {
                                kind = "direct-probe",
                                documentSha256 = expectedHash,
                                rule = id,
                                severity = runtimeSeverity,
                                probe = runtimeEvidence
                            };
                        }
                    if (field == "negative" && !actual.Complete && item.TryGetProperty("expected_stage", out var stage) &&
                        stage.GetString() is "profile" or "xsd" or "rule-or-schema" && item.TryGetProperty("severity", out var expectedSeverity) &&
                        expectedSeverity.GetString() is string directSeverity)
                    {
                        string expectedStage = stage.GetString() == "profile" ? "profile" : "xsd";
                        if (expectedStage == "profile" || (detectedIdentity?.Syntax == expectedSyntax && detectedIdentity.SpecificationId == identity))
                            try
                            {
                                if (schemaFirst.MatchesWithEvidence(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])),
                                identity!, id!, directSeverity, actual, out var directEvidence, expectedSyntax, expectedStage, detectedIdentity?.ProcessId))
                                {
                                    negative = true;
                                    negativeEvidence = new
                                    {
                                        kind = "direct-probe",
                                        documentSha256 = expectedHash,
                                        rule = id,
                                        severity = directSeverity,
                                        probe = directEvidence
                                    };
                                }
                            }
                            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
                            {
                                observed.Add(new
                                {
                                    field,
                                    sha256 = expectedHash,
                                    probeErrorType = ex.GetType().FullName
                                });
                            }
                        continue;
                    }
                    if (!actual.Complete || detectedIdentity is null || detectedIdentity.Syntax != expectedSyntax || detectedIdentity.SpecificationId != identity)
                        continue;
                    var findings = actual.Issues.Where(i => i.Stage == "schematron" && i.Rule == id).ToArray();
                    bool cvdClassification = id == "BR-CL-13" && label is not null && label.Contains("-cvd-", StringComparison.Ordinal) && version == "2026-08-31";
                    if (cvdClassification && field == "positive" && actual.IsValid && !positive)
                    {
                        cvdPositive = CvdClassificationEvidence.Observe(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])), expectedHash, detectedIdentity, actual, false);
                        if (cvdPositive is not null)
                            positive = true;
                    }
                    if (field == "positive" && actual.IsValid && findings.Length == 0 && !cvdClassification)
                    {
                        positive = true;
                        positiveEvidence = new
                        {
                            kind = "complete-valid-positive",
                            documentSha256 = expectedHash,
                            profile = identity,
                            complete = true
                        };
                    }
                    if (field == "positive" && !positive && label == "zugferd-extended" && id == "BR-FXEXT-CII-DT-097a" && findings.Length == 0)
                    {
                        try
                        {
                            constrainedPositive = FerdDate205ConflictProof.Observe(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])), expectedHash, detectedIdentity, actual, positiveTrace, packageRoot);
                            positive = constrainedPositive is not null;
                        }
                        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { observed.Add(new { field, sha256 = expectedHash, conflictProofError = e.GetType().FullName, detail = e.Message }); }
                    }
                    if (field == "positive" && !positive && id == "PEPPOL-COMMON-R046" && version == "3.0.22" && findings.Length == 0)
                    {
                        try
                        {
                            constrainedPositive = PeppolR046ConflictProof.Observe(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])), expectedHash, detectedIdentity, actual, positiveTrace);
                            positive = constrainedPositive is not null;
                        }
                        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException or StackOverflowException)) { observed.Add(new { field, sha256 = expectedHash, conflictProofError = e.GetType().FullName, detail = e.Message }); }
                    }
                    if (field == "negative")
                    {
                        var severity = item.TryGetProperty("severity", out var sev) && sev.ValueKind == JsonValueKind.String ? sev.GetString() : null;
                        if (cvdClassification)
                        {
                            if (item.TryGetProperty("kind", out var kind) && kind.GetString() == "cvd-separated-classification-negative")
                            {
                                cvdNegative = CvdClassificationEvidence.Observe(File.ReadAllBytes(Path.Combine(corpusRoot, "xml", parts[1])), expectedHash, detectedIdentity, actual, true);
                                if (cvdNegative is not null)
                                {
                                    negative = true;
                                    negativeEvidence = cvdNegative;
                                }
                            }
                        }
                        else if (severity is not null && findings.Any(i => i.Severity == severity))
                        {
                            negative = true;
                            negativeEvidence = new
                            {
                                kind = "complete-rule-diagnostic",
                                documentSha256 = expectedHash,
                                profile = identity,
                                rule = id,
                                severity,
                                complete = true
                            };
                        }
                    }
                }
                if (!positive && id is not null && positiveProcesses.Count > 0 &&
                   !(id == "BR-CL-13" && label is not null && label.Contains("-cvd-", StringComparison.Ordinal) && version == "2026-08-31"))
                    foreach (var candidate in reusable)
                    {
                        if (!positiveProcesses.All(process => positiveTrace.SameBinding(
                             new ProfileIdentity(expectedProfileSyntax, identity!, process), candidate.Value.Identity)))
                            continue;
                        if (candidate.Value.Result.Issues.Any(i => i.Rule == id))
                            continue;
                        reusedPositive = positiveTrace.Find(candidate.Value.Bytes, candidate.Key, candidate.Value.Identity, id);
                        if (reusedPositive is not null)
                        {
                            positive = true;
                            break;
                        }
                    }
                negativeEvidence ??= partialNegative;
                var matched = positive && negative;
                if (!matched)
                    failures++;
                results.Add(new
                {
                    profile = label,
                    rule = id,
                    status,
                    positiveWithoutDiagnostic = positive && constrainedPositive is null && cvdPositive is null,
                    negativeDiagnostic = negative,
                    matched,
                    reusedPositive,
                    partialNegative,
                    constrainedPositive,
                    cvdPositive,
                    cvdNegative,
                    positiveEvidence,
                    negativeEvidence,
                    observations = observed
                });
            }
        }
        var report = Environment.GetEnvironmentVariable("RULE_CORPUS_REPLAY_REPORT");
        if (!string.IsNullOrWhiteSpace(report))
            File.WriteAllText(report, JsonSerializer.Serialize(new
            {
                version,
                results,
                boundaryCases,
                limitations = new[] { "A positive case without the rule ID does not prove that the rule context fired.", "Native outcomes do not replace independent reference comparison." }
            }, new JsonSerializerOptions { WriteIndented = true }));
        if (failures != 0)
            throw new InvalidDataException($"Rule corpus replay has {failures} missing or mismatched pairs.");
    }
}
