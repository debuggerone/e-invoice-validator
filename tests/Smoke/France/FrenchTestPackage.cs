// Uses the pinned historical package for composite smoke cases.
using System.Security.Cryptography;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchTestPackage
{
    internal static LoadedRulePackage Create(bool cdar = false, Action<bool, string>? check = null)
    {
        var root = Path.GetFullPath(Path.Combine("var", "ci", "france-smoke", cdar ? "cdar" : "invoice"));
        var digest = cdar ? "6cddca1367d1d5b276f41c3d3ff0d292f53d50a62644ccae565f2ba4c366be69"
                          : "4f2667a8fd3721deac3ddddc02a713d248ac0e03d0edca344ebfa26236b8e654";
        var package = PortableRulePackage.LoadWithTrustedManifestHash(root, digest);
        if (check is not null)
        {
            check(package.IsAuthenticatedSnapshot && !(package with { Standard = "other" }).IsAuthenticatedSnapshot,
                "French package authentication is bound to the captured identity");
            var unsignedRejected = false;
            try { _ = PortableRulePackage.LoadWithIdentity(root); }
            catch (InvalidDataException) { unsignedRejected = true; }
            check(unsignedRejected, "Historical French package rejects missing trust");
            var manifest = File.ReadAllBytes(Path.Combine(root, "manifest.json"));
            using var key = RSA.Create(2048);
            var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            check(PortableRulePackage.LoadSignedWithIdentity(root, key, signature).IsAuthenticatedSnapshot,
                "Historical French package accepts a verified detached signature");
            var copy = Directory.CreateDirectory(Path.Combine("var", "tests", "french-test-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(copy, Path.GetRelativePath(root, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                }
                var asset = Directory.EnumerateFiles(copy, "*.xslt", SearchOption.AllDirectories).First();
                File.AppendAllText(asset, " ");
                var modifiedRejected = false;
                try { _ = PortableRulePackage.LoadWithTrustedManifestHash(copy, digest); }
                catch (InvalidDataException) { modifiedRejected = true; }
                check(modifiedRejected, "Historical French package rejects modified rule assets");
            }
            finally { Directory.Delete(copy, true); }
        }
        return package;
    }
}
