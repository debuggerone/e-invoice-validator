// Demonstrates invoice validation with the SDK.

using EInvoice.SDK;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: ValidateInvoice <trusted-rule-package> <rule-version> <invoice.xml>");
    return 64;
}
try
{
    var info = new FileInfo(args[2]);
    if (info.Length > 40_000_000)
        throw new InvalidDataException("Invoice exceeds the 40 MB limit.");
    var sdk = EInvoiceSdk.FromRulePackage(args[0]);
    var result = sdk.Validate(await File.ReadAllBytesAsync(args[2]), args[1]);
    foreach (var issue in result.Issues)
        Console.WriteLine($"{issue.Severity}: {issue.Rule}: {issue.Message}");
    if (!result.Complete)
    {
        Console.Error.WriteLine("Validation did not complete.");
        return 2;
    }
    return result.IsValid ? 0 : 1;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
