using EInvoice.SDK.Hybrid;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;

internal static class PresentationOptions
{
    internal static HybridInvoicePresentation CliPresentation(string[] args)
    {
        string? culture = null, design = null;
        foreach (var option in args.Skip(11))
        {
            if (option.StartsWith("--culture=", StringComparison.Ordinal) && culture is null) culture = option[10..];
            else if (option.StartsWith("--design=", StringComparison.Ordinal) && design is null) design = option[9..];
            else throw new ArgumentException("Unknown or duplicate presentation option.");
        }
        return HybridInvoicePresentation.Resolve(culture, design);
    }
}
