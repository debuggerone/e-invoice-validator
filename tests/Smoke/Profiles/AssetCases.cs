// Checks rule package assets and integrity verification.

using EInvoice.Validation;
using System.Security.Cryptography;
namespace SmokeCases.Profiles;

internal static class AssetCases
{
    internal static int Run(Action<bool, string> check, string folder)
    {
        var root = Directory.CreateDirectory(Path.Combine(folder, "assets")).FullName;
        Directory.CreateDirectory(Path.Combine(root, "nested"));
        var file = Path.Combine(root, "nested", "rule.xsl");
        File.WriteAllText(file, "fixture");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        var asset = new RuleAsset("nested/rule.xsl", hash);
        var manifest = new RuleAssetManifest("v1", "https://example.org/rules", "fixture-license", [asset]);
        bool Valid(RuleAssetManifest m)
        {
            try
            {
                m.Verify(root);
                return true;
            }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        check(Valid(manifest), "Assets valid checksum");
        check(Valid(manifest with
        {
            Assets = [asset with { Sha256 = hash.ToLowerInvariant() }]
        }), "Assets lowercase hash");
        check(!Valid(manifest with
        {
            Version = ""
        }), "Assets missing version");
        check(!Valid(manifest with
        {
            License = ""
        }), "Assets missing license");
        check(!Valid(manifest with
        {
            Source = "http://example.org"
        }), "Assets insecure source");
        check(!Valid(manifest with
        {
            Assets = []
        }), "Assets empty");
        check(!Valid(manifest with
        {
            Assets = [asset, asset]
        }), "Assets duplicate");
        check(!Valid(manifest with
        {
            Assets = [asset, asset with { Path = "NESTED/rule.xsl" }]
        }), "Assets case collision");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "../rule.xsl" }]
        }), "Assets traversal");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "/rule.xsl" }]
        }), "Assets absolute path");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "nested/../rule.xsl" }]
        }), "Assets embedded traversal");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "nested//rule.xsl" }]
        }), "Assets empty segment");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "C:/rule.xsl" }]
        }), "Assets drive path");
        check(!Valid(manifest with
        {
            Assets = [asset with { Path = "nested/missing.xsl" }]
        }), "Assets missing file");
        check(!Valid(manifest with
        {
            Assets = [asset with { Sha256 = "bad" }]
        }), "Assets malformed hash");
        File.WriteAllText(file, "tampered");
        check(!Valid(manifest), "Assets tampered file");
        return 16;
    }
}
