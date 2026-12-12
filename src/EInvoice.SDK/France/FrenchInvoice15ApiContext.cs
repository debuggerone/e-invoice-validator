namespace EInvoice.SDK.France;

/// <summary>Caller-supplied invoice processing context and authenticated business evidence.</summary>
public sealed record FrenchInvoice15ApiContext
{
    /// <summary>Rejects duplicate JSON properties and noncanonical position keys before deserialization.</summary>
    public static bool HasUnambiguousEvidenceJson(System.Text.Json.JsonElement context)
    {
        static bool Unique(System.Text.Json.JsonElement element)
        {
            if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in element.EnumerateObject()) if (!seen.Add(item.Name) || !Unique(item.Value)) return false;
            }
            else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var item in element.EnumerateArray()) if (!Unique(item)) return false;
            return true;
        }
        static System.Text.Json.JsonElement? Property(System.Text.Json.JsonElement parent, string name)
        {
            if (parent.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            foreach (var property in parent.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
            return null;
        }
        static bool IndexMap(System.Text.Json.JsonElement? element)
        {
            if (element is null || element.Value.ValueKind == System.Text.Json.JsonValueKind.Null) return true;
            if (element.Value.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            var count = 0;
            foreach (var item in element.Value.EnumerateObject())
                if (++count > 10_000 || !int.TryParse(item.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) ||
                    index < 0 || item.Name != index.ToString(System.Globalization.CultureInfo.InvariantCulture)) return false;
            return true;
        }
        if (context.ValueKind != System.Text.Json.JsonValueKind.Object || !Unique(context)) return false;
        var invoice = Property(context, "invoiceContext");
        var notes = invoice is null ? null : Property(invoice.Value, "noteMeanings");
        return IndexMap(Property(context, "noteMeanings")) &&
            (invoice is null || (IndexMap(Property(invoice.Value, "cardDateFormats")) && IndexMap(Property(invoice.Value, "cardDateYears")))) &&
            (notes is null || IndexMap(Property(notes.Value, "meanings")));
    }
    public bool ProcessedAsB2CInternational { get; init; }
    public bool? SellerSirenListedInDirectory { get; init; }
    public bool AddressedToChorusPro { get; init; }
    public bool? BuyerEndpointListedInDirectory { get; init; }
    public FrenchInvoiceContext15Evidence? InvoiceContext { get; init; }
    public bool? SellerInFranchise { get; init; }
    public FrenchBusinessContext15Evidence? BusinessContext { get; init; }
    public IReadOnlyDictionary<string, string>? GroupGrossAmounts { get; init; }
    public IReadOnlyDictionary<int, FrenchNoteMeaning>? NoteMeanings { get; init; }
    public bool? ProcessedAsB2B { get; init; }
    public bool? ExpectsLifecycleStatuses { get; init; }
    public bool? SellerDirectoryActive { get; init; }
    public bool? BuyerDirectoryActive { get; init; }
    public IReadOnlyDictionary<string, string>? DeliverySirens { get; init; }
    public IReadOnlyDictionary<string, bool>? RequiredNoteContent { get; init; }
    public string? ChorusBuyerSiren { get; init; }
    public FrenchChorusDirectoryEvidence? ChorusDirectoryEvidence { get; init; }
    public string? SellerLegalSiren { get; init; }
    public string? BuyerLegalSiren { get; init; }
    public DateOnly? ActualPaymentDate { get; init; }
    public FrenchCorrection15Evidence? CorrectionEvidence { get; init; }
}
