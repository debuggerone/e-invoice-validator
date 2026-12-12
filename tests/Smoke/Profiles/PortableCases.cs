// Checks portable rule packages, profile selection and asset integrity.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using EInvoice.Validation;
using EInvoice.SDK.RuleUpdates;

namespace SmokeCases.Profiles;

internal static class PortableCases
{
    internal static int Run(Action<bool, string> check)
    {
        using var cleanup = new TemporaryPackage();
        var root = cleanup.Root;
        const string ns = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        const string ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var ids = new[] { "urn:factur-x.eu:1p0:minimum", "urn:factur-x.eu:1p0:basicwl", "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic", "urn:cen.eu:en16931:2017", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended" };
        var xsd = Path.Combine(root, "invoice.xsd");
        var sheet = Path.Combine(root, "rules.xsl");
        File.WriteAllText(xsd, $"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}" elementFormDefault="qualified"><xs:element name="CrossIndustryInvoice"><xs:complexType><xs:sequence><xs:element name="ExchangedDocumentContext"><xs:complexType><xs:sequence><xs:any namespace="{ram}" processContents="skip" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:sequence></xs:complexType></xs:element></xs:schema>""");
        File.WriteAllText(sheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>""");
        JsonObject Asset(string path) => new()
        {
            ["path"] = Path.GetFileName(path),
            ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(),
            ["source"] = "https://example.org/test",
            ["license"] = "Test fixture",
            ["distribution"] = "download"
        };
        var profiles = new JsonObject();
        for (int i = 0; i < ids.Length; i++)
            profiles["p" + i] = new JsonObject { ["syntax"] = "CrossIndustryInvoice", ["documentIdentifiers"] = new JsonArray(JsonValue.Create(ids[i])), ["steps"] = JsonNode.Parse("""[{"id":"schema","type":"xsd","artifact":"schema","resultFormat":"schema-diagnostics","onFailure":"stop"},{"id":"rules","type":"xslt","artifact":"rules","resultFormat":"svrl","onFailure":"continue"}]""") };
        var manifest = new JsonObject { ["schemaVersion"] = 1, ["standard"] = "zugferd", ["version"] = "2.5.2", ["artifacts"] = new JsonObject { ["schema"] = Asset(xsd), ["rules"] = Asset(sheet) }, ["profiles"] = profiles };
        void Save() => File.WriteAllText(Path.Combine(root, "manifest.json"), manifest.ToJsonString());
        Save();
        var registry = PortableRulePackage.Load(root);
        var verifiedPackage = PortableRulePackage.LoadWithIdentity(root);
        check(verifiedPackage.IsVerifiedSnapshot && !(verifiedPackage with { Version = "other" }).IsVerifiedSnapshot &&
              !(verifiedPackage with { Registry = new ProfileRuleRegistry([]) }).IsVerifiedSnapshot,
            "Portable snapshot provenance is bound to the registry and identity");
        manifest["standard"] = "france-invoice";
        manifest["version"] = "1.5-partial-facturx-1.10.0";
        Save();
        var fakePartialRejected = false;
        try { _ = PortableRulePackage.LoadWithIdentity(root); }
        catch (InvalidDataException) { fakePartialRejected = true; }
        check(fakePartialRejected, "A self-declared partial French 1.5 manifest is rejected");
        manifest["version"] = "future-fixture";
        Save();
        var unauthenticatedRejected = false;
        try { _ = PortableRulePackage.LoadWithIdentity(root); }
        catch (InvalidDataException) { unauthenticatedRejected = true; }
        check(unauthenticatedRejected, "French packages reject self-declared unsigned manifests");
        var wrongHashRejected = false;
        try { _ = PortableRulePackage.LoadWithTrustedManifestHash(root, new string('0', 64)); }
        catch (InvalidDataException) { wrongHashRejected = true; }
        check(wrongHashRejected, "French packages reject a wrong trusted digest");
        manifest["version"] = "1.4.0.04";
        Save();
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "manifest.json"))));
        var incompleteRejected = false;
        try { _ = PortableRulePackage.LoadWithTrustedManifestHash(root, hash); }
        catch (InvalidDataException) { incompleteRejected = true; }
        check(incompleteRejected, "Historical French invoice package rejects a fabricated authenticated manifest");
        manifest["standard"] = "zugferd";
        manifest["version"] = "2.5.2";
        Save();
        using var signingKey = RSA.Create(2048);
        using var trustedKey = RSA.Create();
        trustedKey.ImportParameters(signingKey.ExportParameters(false));
        byte[] Sign() => signingKey.SignData(File.ReadAllBytes(Path.Combine(root, "manifest.json")), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var signature = Sign();
        var signedRegistry = PortableRulePackage.LoadSigned(root, trustedKey, signature);
        var keyBytes = trustedKey.ExportSubjectPublicKeyInfo();
        var proofBytes = (byte[])signature.Clone();
        var trustSnapshot = new SignedRuleTrust(keyBytes, proofBytes);
        keyBytes[0] ^= 1;
        proofBytes[0] ^= 1;
        _ = trustSnapshot.Load(root);
        bool SignatureRejected(byte[] proof)
        {
            try
            {
                PortableRulePackage.LoadSigned(root, trustedKey, proof);
                return false;
            }
            catch (Exception e) when (e is InvalidDataException or CryptographicException) { return true; }
        }
        using var wrongKey = RSA.Create(2048);
        bool wrongKeyRejected = false;
        try
        {
            PortableRulePackage.LoadSigned(root, wrongKey, signature);
        }
        catch (InvalidDataException) { wrongKeyRejected = true; }
        check(wrongKeyRejected, "Signed package rejects untrusted key");
        var invalidSignature = (byte[])signature.Clone();
        invalidSignature[0] ^= 1;
        check(SignatureRejected(invalidSignature), "Signed package rejects invalid signature");
        File.AppendAllText(Path.Combine(root, "manifest.json"), " ");
        check(SignatureRejected(signature), "Signed package rejects changed manifest bytes");
        Save();
        var validator = new Validator(new SaxonSchematron());
        byte[] Invoice(string id) => System.Text.Encoding.UTF8.GetBytes($"""<r:CrossIndustryInvoice xmlns:r="{ns}" xmlns:a="{ram}"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>{id}</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossIndustryInvoice>""");
        var activationState = new ActivationState();
        var manager = new RuleActivationManager("test", activationState, trustedKey, trustedKey);
        var identityForActivation = new ProfileIdentity(InvoiceSyntax.CrossIndustryInvoice, ids[0], null);
        var activation = new RuleActivationAuthorization("test", 1, "zugferd", "2.5.2",
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, "manifest.json")))).ToLowerInvariant(),
            identityForActivation, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(10));
        byte[] Metadata(RuleActivationAuthorization item) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(item);
        byte[] SignMetadata(byte[] bytes) => signingKey.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var metadata = Metadata(activation);
        var activated = manager.Activate(root, signature, metadata, SignMetadata(metadata),
            candidate => candidate.Validate(Invoice(ids[0]), validator).IsValid);
        check(activated.Validate(Invoice(ids[0]), validator).IsValid &&
            !activated.Validate(Invoice(ids[1]), validator).IsValid, "Rule activation binds the exact authorized profile");
        var replayRejected = false;
        try { manager.Activate(root, signature, metadata, SignMetadata(metadata), _ => true); }
        catch (InvalidOperationException) { replayRejected = true; }
        check(replayRejected, "Rule activation rejects replayed sequence");
        var foreignScope = Metadata(activation with { Scope = "other", Sequence = 2 });
        var foreignRejected = false;
        try { manager.Activate(root, signature, foreignScope, SignMetadata(foreignScope), _ => true); }
        catch (InvalidDataException) { foreignRejected = true; }
        check(foreignRejected, "Rule activation rejects metadata from another scope");
        var expired = Metadata(activation with { Sequence = 2, ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-2), ValidUntil = DateTimeOffset.UtcNow.AddMinutes(-1) });
        var expiredRejected = false;
        try { manager.Activate(root, signature, expired, SignMetadata(expired), _ => true); }
        catch (InvalidDataException) { expiredRejected = true; }
        check(expiredRejected, "Rule activation rejects expired authorizations");
        var newer = Metadata(activation with { Sequence = 2 });
        var smokeRejected = false;
        try { manager.Activate(root, signature, newer, SignMetadata(newer), _ => false); }
        catch (InvalidDataException) { smokeRejected = true; }
        check(smokeRejected && ReferenceEquals(manager.Capture(), activated) && activationState.Read("test").Sequence == 1,
            "Failed staged rule activation retains the previous snapshot and state");
        var restarted = new RuleActivationManager("test", activationState, trustedKey, trustedKey);
        check(restarted.Activate(root, signature, metadata, SignMetadata(metadata), _ => true).Authorization.Sequence == 1,
            "Restart restores only the exact previously authorized snapshot");
        var rollbackMetadata = Metadata(activation with { Sequence = 3 });
        var outcome = restarted.ActivateWithRollback(new(root, signature, newer, SignMetadata(newer)),
            new(root, signature, rollbackMetadata, SignMetadata(rollbackMetadata)), _ => true, _ => false);
        check(outcome.RolledBack && outcome.Active.Authorization.Sequence == 3 && restarted.Capture().Authorization.Sequence == 3,
            "Unhealthy activation rolls back only with fresh signed authorization");
        var supersededRejected = false;
        try { manager.Capture(); }
        catch (InvalidOperationException) { supersededRejected = true; }
        check(supersededRejected && activated.Validate(Invoice(ids[0]), validator).IsValid,
            "Superseded instances reject new captures while existing snapshots stay pinned");
        check(manager.Activate(root, signature, rollbackMetadata, SignMetadata(rollbackMetadata), _ => true).Authorization.Sequence == 3,
            "Another instance adopts the exact authorization already committed to shared state");
        restarted.RetireTrust();
        var revokedRejected = false;
        try { restarted.Capture(); }
        catch (InvalidOperationException) { revokedRejected = true; }
        check(revokedRejected, "Retiring trust rejects new rule captures");
        var journalPath = Path.Combine(root, "activation-state.journal");
        FileRuleActivationState.Initialize(journalPath, "test");
        var journal = new FileRuleActivationState(journalPath, "test");
        check(journal.TryAdvance("test", 0, 1, activation.ManifestSha256) &&
            !journal.TryAdvance("test", 0, 2, activation.ManifestSha256) &&
            new FileRuleActivationState(journalPath, "test").Read("test").Sequence == 1,
            "Activation journal persists monotonic compare-and-advance state");
        var contenders = new[] { 2L, 3L }.Select(sequence => Task.Run(() =>
            new FileRuleActivationState(journalPath, "test").TryAdvance("test", 1, sequence, activation.ManifestSha256))).ToArray();
        Task.WaitAll(contenders);
        check(contenders.Count(task => task.Result) == 1 && journal.Read("test").Sequence > 1,
            "Concurrent journal activations allow exactly one transition from the same sequence");
        using (var broken = new FileStream(journalPath, FileMode.Append, FileAccess.Write, FileShare.None)) broken.WriteByte(0);
        var corruptRejected = false;
        try { journal.Read("test"); }
        catch (InvalidDataException) { corruptRejected = true; }
        check(corruptRejected, "Interrupted activation journal fails closed");
        using (var oldRules = new TemporaryPackage())
        using (var newRules = new TemporaryPackage())
        {
            void PrepareComparisonPackage(string target, string version, string severity)
            {
                File.Copy(xsd, Path.Combine(target, "invoice.xsd"));
                var targetSheet = Path.Combine(target, "rules.xsl");
                File.WriteAllText(targetSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><svrl:failed-assert id="DE-R-T02" location="/invoice" flag="{severity}"><svrl:text>Example</svrl:text></svrl:failed-assert></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
                var copy = (JsonObject)manifest.DeepClone();
                copy["version"] = version;
                copy["artifacts"]!["rules"] = Asset(targetSheet);
                File.WriteAllText(Path.Combine(target, "manifest.json"), copy.ToJsonString());
            }
            PrepareComparisonPackage(oldRules.Root, "old", "warning");
            PrepareComparisonPackage(newRules.Root, "new", "error");
            var runner = new RuleUpdateComparison(oldRules.Root, newRules.Root);
            var comparison = runner.Compare(Invoice(ids[0]));
            var unsupported = runner.Compare(Invoice("urn:unsupported"));
            check(unsupported.OldResult.Outcome == "incomplete" && unsupported.NewResult.Outcome == "incomplete" && unsupported.Findings is null,
                "Rule-update comparison does not infer changes from incomplete validation");
            var identity = new ProfileIdentity(InvoiceSyntax.CrossIndustryInvoice, ids[0], null);
            var timeline = new RuleTimeline([
                new(identity, oldRules.Root, comparison.OldPackage.ManifestSha256, "old", new DateOnly(2024, 12, 1), new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1)),
                new(identity, newRules.Root, comparison.NewPackage.ManifestSha256, "new", new DateOnly(2025, 12, 1), new DateOnly(2026, 1, 1), null)
            ]);
            check(timeline.Resolve(identity, new DateOnly(2025, 12, 31)).Package.Version == "old" &&
                timeline.Resolve(identity, new DateOnly(2026, 1, 1)).Package.Version == "new",
                "Historical rule selection respects exact effective boundaries");
            var gapRejected = false;
            try { timeline.Resolve(identity, new DateOnly(2024, 12, 31)); }
            catch (InvalidOperationException) { gapRejected = true; }
            check(gapRejected, "Historical rule selection rejects uncovered dates");
            var history = timeline.Validate(Invoice(ids[0]), new DateOnly(2025, 6, 1));
            using var historyStream = new MemoryStream();
            history.WriteTo(historyStream);
            check(history.Result.Outcome == "valid" && history.ManifestSha256 == comparison.OldPackage.ManifestSha256 && historyStream.Length > 0,
                "Historical validation records its input and rule context");
            var overlapRejected = false;
            try
            {
                _ = new RuleTimeline([
                    new(identity, oldRules.Root, comparison.OldPackage.ManifestSha256, "old", new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 1), null),
                    new(identity, newRules.Root, comparison.NewPackage.ManifestSha256, "new", new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1), null)
                ]);
            }
            catch (ArgumentException) { overlapRejected = true; }
            check(overlapRejected, "Historical rule selection rejects overlapping intervals");
            check(comparison.OldResult.Outcome == "valid" && comparison.NewResult.Outcome == "rejected" &&
                comparison.Findings?.SeverityChanged is [{ Before.Severity: "warning", After.Severity: "error" }] &&
                comparison.OldPackage.ManifestSha256 != comparison.NewPackage.ManifestSha256,
                "Rule-update comparison identifies severity changes and captured package identities");
        }
        check(signedRegistry.Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Signed package validates with trusted key");
        var customValidator = new Validator(new SnapshotStub());
        check(registry.Validate(Invoice(ids[0]), "2.5.2", customValidator).IsValid, "Custom snapshot engine executes portable rules");
        check(registry.Validate(Invoice(ids[0]), "2.5.2", customValidator).IsValid, "Custom snapshot engine cannot mutate registry snapshot");
        registry.Prewarm(new SaxonSchematron());
        var parallel = new bool[32];
        Parallel.For(0, parallel.Length, i => parallel[i] = registry.Validate(Invoice(ids[i % ids.Length]), "2.5.2", validator).IsValid);
        check(parallel.All(x => x), "Portable cached profiles validate concurrently without cross-contamination");
        PortableRulePackage.InvalidateCaches();
        check(PortableRulePackage.Load(root).Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Portable package recompiles after cache invalidation");
        if (!OperatingSystem.IsWindows())
        {
            // A link to identical bytes must still be rejected, including the manifest itself.
            var manifestPath = Path.Combine(root, "manifest.json");
            var manifestCopy = Path.Combine(root, "manifest-copy.json");
            File.Move(manifestPath, manifestCopy);
            File.CreateSymbolicLink(manifestPath, manifestCopy);
            bool linkRejected = false;
            try
            {
                PortableRulePackage.Load(root);
            }
            catch (InvalidDataException) { linkRejected = true; }
            check(linkRejected, "Portable rejects linked manifest");
            File.Delete(manifestPath);
            File.Move(manifestCopy, manifestPath);
            var schemaCopy = Path.Combine(root, "schema-copy.xsd");
            File.Move(xsd, schemaCopy);
            File.CreateSymbolicLink(xsd, schemaCopy);
            linkRejected = false;
            try
            {
                PortableRulePackage.Load(root);
            }
            catch (InvalidDataException) { linkRejected = true; }
            check(linkRejected, "Portable rejects linked asset even when bytes match");
            File.Delete(xsd);
            File.Move(schemaCopy, xsd);

            var good = File.ReadAllBytes(sheet);
            var bad = System.Text.Encoding.UTF8.GetBytes("not a verified stylesheet");
            var writer = Task.Run(() =>
            {
                for (int i = 0; i < 80; i++)
                {
                    var replacement = Path.Combine(root, "replacement-" + i);
                    File.WriteAllBytes(replacement, i % 2 == 0 ? bad : good);
                    File.Move(replacement, sheet, true);
                }
            });
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    var captured = PortableRulePackage.Load(root);
                    check(captured.Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Concurrent replacement executes only verified snapshot");
                }
                catch (InvalidDataException) { }
            }
            writer.GetAwaiter().GetResult();
            File.WriteAllBytes(sheet, good);
            check(PortableRulePackage.Load(root).Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Verified package works after rollback");
        }
        if (OperatingSystem.IsWindows())
        {
            // Win32 ordinarily aliases trailing-dot names to the existing file.
            manifest["artifacts"]!["schema"]!["path"] = "invoice.xsd.";
            Save();
            bool aliasRejected = false;
            try
            {
                PortableRulePackage.Load(root);
            }
            catch (InvalidDataException) { aliasRejected = true; }
            check(aliasRejected, "Portable rejects Windows trailing-dot path aliases");
            manifest["artifacts"]!["schema"]!["path"] = "invoice.xsd";
            Save();
        }
        var originalSchema = File.ReadAllBytes(xsd);
        File.AppendAllText(xsd, " ");
        bool schemaRejected = false;
        try
        {
            PortableRulePackage.Load(root);
        }
        catch (InvalidDataException) { schemaRejected = true; }
        check(schemaRejected, "Cached schema does not bypass package hash verification");
        check(SignatureRejected(signature), "Signed package rejects changed asset despite valid manifest signature");
        File.WriteAllBytes(xsd, originalSchema);
        for (int i = 0; i < 10; i++)
        {
            manifest["version"] = "cache-" + i;
            Save();
            PortableRulePackage.Load(root);
        }
        manifest["version"] = "2.5.2";
        Save();
        check(PortableRulePackage.Load(root).Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Portable schemas reload after bounded cache eviction");
        foreach (var id in ids)
            check(registry.Validate(Invoice(id), "2.5.2", validator).IsValid, "Portable profile " + id);
        var processXml = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Invoice(ids[0])).Replace("<a:GuidelineSpecifiedDocumentContextParameter>", "<a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>urn:test:process</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter><a:GuidelineSpecifiedDocumentContextParameter>"));
        check(registry.Validate(processXml, "2.5.2", validator).IsValid, "ZUGFeRD optional process ID");
        check(!registry.Validate(Invoice(ids[0]), "unknown", validator).IsValid, "Portable unknown version");
        check(!registry.Validate(Invoice("urn:unknown"), "2.5.2", validator).IsValid, "Portable unknown profile");
        bool Reject()
        {
            try
            {
                PortableRulePackage.Load(root);
                return false;
            }
            catch (InvalidDataException) { return true; }
            catch (FileNotFoundException) { return true; }
        }
        var original = File.ReadAllBytes(sheet);
        File.AppendAllText(sheet, " ");
        check(Reject(), "Portable rejects modified rule");
        check(registry.Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Registered snapshot survives stylesheet replacement");
        PortableRulePackage.InvalidateCaches();
        check(registry.Validate(Invoice(ids[0]), "2.5.2", validator).IsValid, "Registered snapshot survives cache invalidation");
        File.WriteAllBytes(sheet, original);
        File.Delete(sheet);
        check(Reject(), "Portable rejects missing file");
        File.WriteAllBytes(sheet, original);
        profiles["p0"]!["steps"]![1]!["dependencies"] = new JsonArray(JsonValue.Create("missing"));
        Save();
        check(Reject(), "Portable rejects unknown dependency");
        // Independent synthetic UBL packages exercise exact process matching without upstream downloads.
        const string cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        const string spec = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
        const string process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
        int ublChecks = 0;
        foreach (var (syntax, element) in new[] { ("UblInvoice", "Invoice"), ("UblCreditNote", "CreditNote") })
        {
            var ublNs = "urn:oasis:names:specification:ubl:schema:xsd:" + element + "-2";
            File.WriteAllText(xsd, $"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ublNs}" elementFormDefault="qualified"><xs:element name="{element}"><xs:complexType><xs:sequence><xs:any namespace="{cbc}" processContents="skip" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:schema>""");
            manifest["standard"] = "peppol";
            manifest["version"] = "3.0.22";
            manifest["artifacts"]!["schema"] = Asset(xsd);
            profiles.Clear();
            profiles["ubl"] = new JsonObject { ["syntax"] = syntax, ["documentIdentifiers"] = new JsonArray(JsonValue.Create(spec)), ["processIdentifiers"] = new JsonArray(JsonValue.Create(process)), ["steps"] = JsonNode.Parse("""[{"id":"schema","type":"xsd","artifact":"schema","resultFormat":"schema-diagnostics","onFailure":"stop"},{"id":"rules","type":"xslt","artifact":"rules","resultFormat":"svrl","onFailure":"continue"}]""") };
            Save();
            var ublRegistry = PortableRulePackage.Load(root);
            byte[] Ubl(string? id) => System.Text.Encoding.UTF8.GetBytes($"<{element} xmlns='{ublNs}' xmlns:cbc='{cbc}'><cbc:CustomizationID>{spec}</cbc:CustomizationID>" + (id is null ? "" : $"<cbc:ProfileID>{id}</cbc:ProfileID>") + $"</{element}>");
            check(ublRegistry.Validate(Ubl(process), "3.0.22", validator).IsValid, "Portable " + syntax + " exact process");
            check(!ublRegistry.Validate(Ubl("urn:wrong"), "3.0.22", validator).IsValid, "Portable " + syntax + " rejects wrong process");
            check(!ublRegistry.Validate(Ubl(null), "3.0.22", validator).IsValid, "Portable " + syntax + " rejects missing process");
            manifest["standard"] = "pint-jp";
            const string pintSpec = "urn:peppol:pint:billing-1@jp-1";
            const string pintJapanAlternativeSpec = "urn:fdc:peppol:jp:billing:3.0";
            const string pintProcess = "urn:peppol:bis:billing";
            const string pintJapanAlternative = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
            profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create(pintSpec), JsonValue.Create(pintJapanAlternativeSpec));
            profiles["ubl"]!["processIdentifiers"] = new JsonArray(JsonValue.Create(pintProcess), JsonValue.Create(pintJapanAlternative));
            Save();
            var pintRegistry = PortableRulePackage.Load(root);
            byte[] PintUbl(string id) => System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Ubl(id)).Replace(spec, pintSpec, StringComparison.Ordinal));
            check(pintRegistry.Validate(PintUbl(pintProcess), "3.0.22", validator).IsValid &&
                  pintRegistry.Validate(PintUbl(pintJapanAlternative), "3.0.22", validator).IsValid &&
                  pintRegistry.Validate(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(PintUbl(pintProcess)).Replace(pintSpec, pintJapanAlternativeSpec, StringComparison.Ordinal)), "3.0.22", validator).IsValid &&
                  !pintRegistry.Validate(PintUbl("urn:wrong"), "3.0.22", validator).IsValid, "PINT " + syntax + " requires the registered process");
            profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create("urn:peppol:pint:billing-1@sg-1"));
            Save();
            check(Reject(), "PINT " + syntax + " rejects another jurisdiction identity");
            foreach (var (standard, identifier) in new[]
            {
                ("pint-ae", "urn:peppol:pint:billing-1@ae-1"),
                ("pint-om", "urn:peppol:pint:billing-1@om-1")
            })
            {
                manifest["standard"] = standard;
                profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create(identifier));
                profiles["ubl"]!["processIdentifiers"] = new JsonArray(JsonValue.Create(pintProcess));
                Save();
                var countryRegistry = PortableRulePackage.Load(root);
                var countryXml = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Ubl(pintProcess)).Replace(spec, identifier, StringComparison.Ordinal));
                check(countryRegistry.Validate(countryXml, "3.0.22", validator).IsValid, standard + " " + syntax + " selects its exact identifier");
            }
            const string selfBillingProcess = "urn:peppol:bis:selfbilling";
            foreach (var (standard, identifier) in new[]
            {
                ("pint-ae-sb", "urn:peppol:pint:selfbilling-1@ae-1"),
                ("pint-om-sb", "urn:peppol:pint:selfbilling-1@om-1")
            })
            {
                manifest["standard"] = standard;
                profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create(identifier));
                profiles["ubl"]!["processIdentifiers"] = new JsonArray(JsonValue.Create(selfBillingProcess));
                Save();
                var countryRegistry = PortableRulePackage.Load(root);
                byte[] CountryXml(string processId) => System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Ubl(processId)).Replace(spec, identifier, StringComparison.Ordinal));
                check(countryRegistry.Validate(CountryXml(selfBillingProcess), "3.0.22", validator).IsValid &&
                      !countryRegistry.Validate(CountryXml(pintProcess), "3.0.22", validator).IsValid,
                    standard + " " + syntax + " requires the self-billing process");
                profiles["ubl"]!["processIdentifiers"] = new JsonArray(JsonValue.Create(pintProcess));
                Save();
                check(Reject(), standard + " " + syntax + " rejects a billing process in the manifest");
            }
            manifest["standard"] = "pint-jp";
            profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create(pintSpec), JsonValue.Create(pintJapanAlternativeSpec));
            manifest["standard"] = "pint-unknown";
            Save();
            check(Reject(), "PINT " + syntax + " rejects an unsupported jurisdiction");
            manifest["standard"] = "pint-jp";
            profiles["ubl"]!.AsObject().Remove("processIdentifiers");
            Save();
            check(Reject(), "PINT " + syntax + " rejects missing manifest process");
            manifest["standard"] = "peppol";
            profiles["ubl"]!["documentIdentifiers"] = new JsonArray(JsonValue.Create(spec));
            Save();
            check(Reject(), "Portable " + syntax + " rejects missing manifest process");
            manifest["standard"] = "xrechnung";
            manifest["version"] = "2026-08-31";
            Save();
            var xrRegistry = PortableRulePackage.Load(root);
            check(xrRegistry.Validate(Ubl("urn:alternative:process"), "2026-08-31", validator).IsValid, "XRechnung " + syntax + " selection allows alternative process for rule evaluation");
            check(xrRegistry.Validate(Ubl(null), "2026-08-31", validator).IsValid, "XRechnung " + syntax + " selection defers missing process to rules");
            manifest["standard"] = "en16931";
            manifest["version"] = "1.3.17";
            Save();
            var enRegistry = PortableRulePackage.Load(root);
            check(enRegistry.Validate(Ubl("urn:alternative:process"), "1.3.17", validator).IsValid, "EN16931 " + syntax + " selection allows alternative process for rule evaluation");
            ublChecks += 17;
        }
        return 11 + ublChecks;
    }
    private sealed class SnapshotStub : ISnapshotSchematron
    {
        public System.Xml.Linq.XDocument Evaluate(byte[] xml, string stylesheet) => throw new InvalidOperationException();
        public System.Xml.Linq.XDocument EvaluateSnapshot(byte[] xml, string stylesheet, IReadOnlyDictionary<string, byte[]> assets)
        {
            if (assets[new Uri(Path.GetFullPath(stylesheet)).AbsoluteUri][0] != (byte)'<')
                throw new InvalidDataException("Snapshot was mutated");
            assets.Values.First()[0] = 0;
            return System.Xml.Linq.XDocument.Parse("<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'/>");
        }
    }
    private sealed class ActivationState : IRuleActivationState
    {
        private long sequence;
        private string? hash;
        public RuleActivationStateRecord Read(string scope) => new(sequence, hash);
        public bool TryAdvance(string scope, long expectedSequence, long nextSequence, string authorizationSha256)
        {
            if (sequence != expectedSequence) return false;
            sequence = nextSequence;
            hash = authorizationSha256;
            return true;
        }
    }
    private sealed class TemporaryPackage : IDisposable
    {
        public string Root { get; } = Directory.CreateDirectory(Path.Combine("var", "tests", "portable-rules-" + Guid.NewGuid().ToString("N"))).FullName;
        public void Dispose() => Directory.Delete(Root, true);
    }
}
