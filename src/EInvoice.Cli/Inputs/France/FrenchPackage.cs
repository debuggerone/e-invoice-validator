using System.Security.Cryptography;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;
using static CliFiles;

internal static class FrenchPackage
{
    internal static LoadedRulePackage LoadFrenchPackage(string packagePath, string? publicKeyPath, string? signaturePath, string? manifestHash)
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
}
