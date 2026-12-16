// Checks offline asset installation using synthetic rule and tool data.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EInvoice.SDK.Provisioning;
using EInvoice.Validation;

internal static class OfflineAssetCases
{
    public static void Run()
    {
        var parent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "var", "tests", "offline-" + Guid.NewGuid().ToString("N")));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(parent);
        else Directory.CreateDirectory(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var schema = Encoding.UTF8.GetBytes("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"invoice\" type=\"xs:string\"/></xs:schema>");
            var sheet = Encoding.UTF8.GetBytes("<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"/></xsl:stylesheet>");
            string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
            var ruleManifest = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1, standard = "zugferd", version = "1",
                artifacts = new Dictionary<string, object>
                {
                    ["schema"] = new { path = "schema.xsd", sha256 = Hash(schema), source = "https://example.invalid/schema", license = "synthetic", distribution = "bundled" },
                    ["rules"] = new { path = "rules.xsl", sha256 = Hash(sheet), source = "https://example.invalid/rules", license = "synthetic", distribution = "bundled" }
                },
                profiles = new Dictionary<string, object> { ["test"] = new { syntax = "CrossIndustryInvoice", documentIdentifiers = new[] { "test" },
                    steps = new object[] { new { id = "schema", type = "xsd", artifact = "schema", resultFormat = "schema-diagnostics", onFailure = "stop" },
                        new { id = "rules", type = "xslt", artifact = "rules", resultFormat = "svrl", onFailure = "continue" } } } }
            });
            var files = new Dictionary<string, byte[]>
            {
                ["rules/example/manifest.json"] = ruleManifest, ["rules/example/schema.xsd"] = schema,
                ["rules/example/rules.xsl"] = sheet, ["tools/example"] = "synthetic tool"u8.ToArray(), ["licenses/notice.txt"] = "synthetic license"u8.ToArray(),
                ["profiles/runtime.json"] = JsonSerializer.SerializeToUtf8Bytes(new OfflineRuntimeProfile(1, "rules/example", "1", Qpdf: "TOOLS/EXAMPLE"), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
                ["profiles/bad.json"] = JsonSerializer.SerializeToUtf8Bytes(new OfflineRuntimeProfile(1, "rules/example", "1", Qpdf: "licenses/notice.txt"), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
                ["profiles/unknown.json"] = JsonSerializer.SerializeToUtf8Bytes(new OfflineRuntimeProfile(1, "rules/unknown", "1"), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
            };
            var entries = files.Select(pair => new OfflineAssetFile(pair.Key, Hash(pair.Value), pair.Key.StartsWith("rules/", StringComparison.Ordinal) ? "rule" : pair.Key.StartsWith("tools/", StringComparison.Ordinal) ? "tool" : pair.Key.StartsWith("profiles/", StringComparison.Ordinal) ? "data" : "notice",
                pair.Key.StartsWith("licenses/", StringComparison.Ordinal) ? null : "synthetic", pair.Key.StartsWith("licenses/", StringComparison.Ordinal) ? null : "licenses/notice.txt", pair.Key == "tools/example")).ToArray();
            var descriptor = JsonSerializer.SerializeToUtf8Bytes(new OfflineAssetManifest(1, entries, ["rules/example"]), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            string Bundle(string name, byte[] inventory, string? extra = null)
            {
                var path = Path.Combine(parent, name);
                using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
                void Add(string entryName, byte[] bytes)
                {
                    using var stream = archive.CreateEntry(entryName).Open();
                    stream.Write(bytes);
                }
                Add("offline-assets.json", inventory);
                foreach (var pair in files) Add(pair.Key, pair.Value);
                if (extra is not null) Add(extra, [1]);
                return path;
            }
            var bundle = Bundle("valid.zip", descriptor);
            var digest = Hash(File.ReadAllBytes(bundle));
            var cachePath = Path.Combine(parent, "cache");
            var cache = new RuleCache(cachePath, PortableRulePackage.LoadWithIdentity);
            var active = cache.InstallAsync(bundle, digest, ["profiles/runtime.json"], false).GetAwaiter().GetResult();
            if (cache.Current().Single().Package.Version != "1") throw new Exception("Cache activation failed.");
            cache.InstallAsync("absent.zip", digest, ["profiles/runtime.json"], true).GetAwaiter().GetResult();
            Directory.Delete(Path.Combine(cachePath, digest), true);
            if (cache.Rollback().ArchiveSha256 != active.ArchiveSha256 || cache.Current().Count != 1)
                throw new Exception("Offline cache recovery failed.");
            var destination = Path.Combine(parent, "installed");
            var installed = OfflineAssetInstaller.Install(bundle, digest, destination);
            if (installed.FileCount != files.Count || installed.RulePackages.Single() != "rules/example" ||
                !File.ReadAllBytes(Path.Combine(destination, "tools", "example")).SequenceEqual(files["tools/example"]))
                throw new Exception("Offline bundle was not installed correctly.");
            if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(Path.Combine(destination, "tools", "example")) & UnixFileMode.UserExecute) == 0)
                throw new Exception("Offline tool executable mode was not restored.");
            var runtime = OfflineRuntime.Load(destination, "PROFILES/RUNTIME.JSON");
            if (runtime.RuleVersion != "1" || runtime.RulePackage != Path.Combine(destination, "rules", "example") ||
                runtime.Qpdf != Path.Combine(destination, "tools", "example") || runtime.VeraPdf is not null)
                throw new Exception("Offline runtime did not resolve its verified assets.");
            using var signingKey = RSA.Create(2048);
            var signature = signingKey.SignData(File.ReadAllBytes(Path.Combine(destination, "rules", "example", "manifest.json")), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            var signedTrust = new SignedRuleTrust(signingKey.ExportSubjectPublicKeyInfo(), signature);
            var authenticated = false;
            _ = OfflineRuntime.Load(destination, "profiles/runtime.json", path => { authenticated = true; return signedTrust.LoadWithIdentity(path); });
            if (!authenticated) throw new Exception("Offline runtime skipped the configured rule trust boundary.");
            void Reject(Action action)
            {
                try { action(); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or JsonException) { return; }
                throw new Exception("Unsafe offline bundle was accepted.");
            }
            Reject(() => OfflineAssetInstaller.Install(bundle, new string('0', 64), Path.Combine(parent, "wrong-hash")));
            Reject(() => OfflineAssetInstaller.Install(bundle, digest, destination));
            Reject(() => OfflineRuntime.Load(destination, "../runtime.json"));
            Reject(() => OfflineRuntime.Load(destination, "profiles/bad.json"));
            Reject(() => OfflineRuntime.Load(destination, "profiles/unknown.json"));
            using var wrongKey = RSA.Create(2048);
            var wrongTrust = new SignedRuleTrust(wrongKey.ExportSubjectPublicKeyInfo(), signature);
            Reject(() => OfflineRuntime.Load(destination, "profiles/runtime.json", wrongTrust.LoadWithIdentity));
            var installedTool = Path.Combine(destination, "tools", "example");
            File.AppendAllText(installedTool, "changed");
            Reject(() => OfflineRuntime.Load(destination, "profiles/runtime.json"));
            File.WriteAllBytes(installedTool, files["tools/example"]);
            if (!OperatingSystem.IsWindows())
            {
                var originalTool = installedTool + ".original";
                File.Move(installedTool, originalTool);
                try
                {
                    File.CreateSymbolicLink(installedTool, originalTool);
                    Reject(() => OfflineRuntime.Load(destination, "profiles/runtime.json"));
                }
                finally { File.Delete(installedTool); File.Move(originalTool, installedTool); }
            }
            var unsafeBundle = Bundle("unsafe.zip", descriptor, "../escape");
            Reject(() => OfflineAssetInstaller.Install(unsafeBundle, Hash(File.ReadAllBytes(unsafeBundle)), Path.Combine(parent, "unsafe")));
            var noNotice = JsonSerializer.SerializeToUtf8Bytes(new OfflineAssetManifest(1,
                entries.Select(x => x.Kind == "tool" ? x with { Notice = "missing" } : x).ToArray(), ["rules/example"]), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            var badNotice = Bundle("notice.zip", noNotice);
            Reject(() => OfflineAssetInstaller.Install(badNotice, Hash(File.ReadAllBytes(badNotice)), Path.Combine(parent, "notice")));
            if (Directory.Exists(Path.Combine(parent, "wrong-hash")) || Directory.Exists(Path.Combine(parent, "unsafe")) || Directory.Exists(Path.Combine(parent, "notice")))
                throw new Exception("Failed offline installation left a destination behind.");
        }
        finally { Directory.Delete(parent, recursive: true); }
    }
}
