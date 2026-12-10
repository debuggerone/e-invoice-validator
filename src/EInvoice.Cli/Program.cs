// Provides the command-line interface for invoice operations.

using System.Text.Json;
using System.Security.Cryptography;
using EInvoice.SDK;
using EInvoice.SDK.Invoices;
using EInvoice.SDK.RuleUpdates;
using EInvoice.Validation;

static int Usage(int exitCode = 64)
{
    var output = exitCode == 0 ? Console.Out : Console.Error;
    output.WriteLine("Usage:");
    output.WriteLine("  einvoice inspect <invoice.xml>");
    output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy]");
    output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml>");
    output.WriteLine("  einvoice compare-rules <old-package-root> <new-package-root> [--human] <invoice.xml> [more invoices...]");
    output.WriteLine("  einvoice validate-signed <rule-package-root> <rule-version> <invoice.xml> <public-key.pem> <signature-file>");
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
    if (args.Length == 3 && args[0] == "rules-init-state")
    {
        FileRuleActivationState.Initialize(Path.GetFullPath(args[2]), args[1]);
        Console.WriteLine("Rule activation state initialized.");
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
    if (args.Length > 0 && (args[0] is "validate" or "validate-signed" or "compare-rules"))
    {
        Console.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = ex.GetType().Name }));
        Console.Error.WriteLine(ex.Message);
        return 3;
    }
    Console.Error.WriteLine(ex.Message);
    return 2;
}
