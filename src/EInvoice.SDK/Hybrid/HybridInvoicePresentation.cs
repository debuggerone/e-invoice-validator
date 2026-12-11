// Resolves a consistent presentation selection across SDK, CLI and HTTP.

using System.Globalization;

namespace EInvoice.SDK.Hybrid;

public sealed record HybridInvoicePresentation(CultureInfo Culture, HybridInvoiceDesign Design)
{
    public static HybridInvoicePresentation Resolve(string? culture, string? design)
    {
        if (culture is { Length: > 85 } || culture is "") throw new ArgumentException("Invalid presentation culture.", nameof(culture));
        var selectedCulture = culture is null ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(culture);
        var selectedDesign = HybridInvoiceDesign.Classic;
        if (design is not null && (!Enum.GetNames<HybridInvoiceDesign>().Contains(design, StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse(design, ignoreCase: true, out selectedDesign)))
            throw new ArgumentException("Unknown invoice design.", nameof(design));
        return new(selectedCulture, selectedDesign);
    }
}
