// Maps a verified offline runtime profile to existing supervised CLI commands.

using EInvoice.SDK.Provisioning;
using EInvoice.Validation;

internal sealed class CliOfflineUsageException : Exception { }

internal static class CliOffline
{
    internal static string[] Resolve(string[] args, Func<string, LoadedRulePackage> loadPackage)
    {
        if (args.Length < 5 || args.Length > 11) throw new CliOfflineUsageException();
        if (!Path.IsPathFullyQualified(args[3])) throw new ArgumentException("An absolute offline work directory is required.");
        var command = args[4];
        var extra = args[5..];
        var valid = command switch
        {
            "doctor" => extra.Length == 0,
            "issue-xml" => extra.Length == 2,
            "issue-xml-v2" => extra.Length == 3 || extra.Length == 4 && extra[3] == "--calculate",
            "issue-xml-batch" => extra.Length == 2 || (extra.Length == 3 && extra[2] == "--large-input"),
            "issue-pdf" => extra.Length is >= 3 and <= 5,
            "issue-existing-pdf" or "embed-pdf" => extra.Length == 4,
            "compare-pdf" or "extract-pdf" => extra.Length is >= 2 and <= 4,
            "render-html" => extra.Length is >= 3 and <= 6,
            _ => false
        };
        if (!valid) throw new CliOfflineUsageException();
        var paths = OfflineRuntime.Load(args[1], args[2], loadPackage);
        var work = Path.GetFullPath(args[3]);
        if (paths.JavaHome is not null) Environment.SetEnvironmentVariable("JAVA_HOME", paths.JavaHome);
        foreach (var (name, value) in new[]
        {
            ("EINVOICE_QPDF_PATH", paths.Qpdf), ("EINVOICE_VERAPDF_PATH", paths.VeraPdf),
            ("EINVOICE_GHOSTSCRIPT_PATH", paths.Ghostscript), ("EINVOICE_PDFTOTEXT_PATH", paths.PdfText),
            ("EINVOICE_HYBRID_ICC_PATH", paths.Icc), ("EINVOICE_HYBRID_FONT_PATH", paths.Font),
            ("EINVOICE_HYBRID_WORK_PATH", (string?)work)
        }) Environment.SetEnvironmentVariable(name, value);
        string Required(string? value) => value ?? throw new InvalidDataException("The offline runtime profile is missing an asset required by this command.");
        return command switch
        {
            "doctor" when extra.Length == 0 => [command, paths.RulePackage],
            "issue-xml" when extra.Length == 2 => [command, paths.RulePackage, paths.RuleVersion, .. extra],
            "issue-xml-v2" when extra.Length == 3 || extra.Length == 4 && extra[3] == "--calculate" => [command, paths.RulePackage, paths.RuleVersion, .. extra],
            "issue-xml-batch" when extra.Length == 2 || (extra.Length == 3 && extra[2] == "--large-input") => [command, paths.RulePackage, paths.RuleVersion, .. extra],
            "issue-pdf" when extra.Length is >= 3 and <= 5 => [command, paths.RulePackage, paths.RuleVersion,
                extra[0], extra[1], extra[2], Required(paths.Icc), Required(paths.Font), Required(paths.Qpdf), Required(paths.VeraPdf), work, .. extra[3..]],
            "issue-existing-pdf" when extra.Length == 4 => [command, paths.RulePackage, paths.RuleVersion,
                extra[0], extra[1], extra[2], extra[3], Required(paths.Icc), Required(paths.Ghostscript), Required(paths.Qpdf), Required(paths.VeraPdf), Required(paths.PdfText), work],
            "embed-pdf" when extra.Length == 4 => [command, paths.RulePackage, paths.RuleVersion,
                extra[0], extra[1], extra[2], extra[3], Required(paths.Qpdf), Required(paths.VeraPdf), work],
            "compare-pdf" when extra.Length is >= 2 and <= 4 => [command, extra[0], extra[1], Required(paths.Qpdf), Required(paths.VeraPdf), Required(paths.PdfText), work, .. extra[2..]],
            "extract-pdf" when extra.Length is >= 2 and <= 4 => [command, extra[0], extra[1], Required(paths.Qpdf), Required(paths.VeraPdf), work, .. extra[2..]],
            "render-html" when extra.Length is >= 3 and <= 6 => [command, .. extra],
            _ => throw new CliOfflineUsageException()
        };
    }
}
