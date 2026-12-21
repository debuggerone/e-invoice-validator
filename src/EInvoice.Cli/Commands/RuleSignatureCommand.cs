using System.Security.Cryptography;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;
using static CliFiles;

internal static class RuleSignatureCommand
{
    internal static async Task<int?> Run(string[] args)
    {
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
        return null;
    }
}
