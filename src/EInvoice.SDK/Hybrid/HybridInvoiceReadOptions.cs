// Resolves the same PDF validation selections for SDK, CLI and HTTP consumers.

namespace EInvoice.SDK.Hybrid;

/// <summary>Selections used when independently reading or comparing a hybrid PDF.</summary>
public sealed record HybridInvoiceReadOptions(PdfA3Level Level, HybridInvoiceJurisdiction Jurisdiction)
{
    public static HybridInvoiceReadOptions Resolve(string? level = null, string? jurisdiction = null)
    {
        var selectedLevel = (level ?? "3b").ToLowerInvariant() switch
        {
            "3a" => PdfA3Level.A,
            "3b" => PdfA3Level.B,
            "3u" => PdfA3Level.U,
            _ => throw new ArgumentException("Unknown PDF/A level.", nameof(level))
        };
        var selectedJurisdiction = (jurisdiction ?? "factur-x").ToLowerInvariant() switch
        {
            "factur-x" => HybridInvoiceJurisdiction.FacturX,
            "germany" => HybridInvoiceJurisdiction.Germany,
            _ => throw new ArgumentException("Unknown hybrid jurisdiction.", nameof(jurisdiction))
        };
        return new(selectedLevel, selectedJurisdiction);
    }
}
