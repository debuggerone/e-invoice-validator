// Expose the MIT catalogue through the existing SDK without a runtime dependency.
using EInvoice.SDK.InternalGuidance;
using EInvoice.Validation;

namespace EInvoice.SDK.RuleUpdates;

public sealed record DiagnosticAdvice(string Rule, string BusinessTerm, string Field, string Hint, string? Location)
{
    public string? BusinessGroup { get; init; }
    public string? FieldPath { get; init; }
    public string? Cause { get; init; }
    public string? Source { get; init; }
}

public static class DiagnosticGuidance
{
    public static DiagnosticAdvice? Find(Issue issue, ProfileIdentity? profile) => Find(issue, profile, "en");

    public static DiagnosticAdvice? Find(Issue issue, ProfileIdentity? profile, string language)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Stage != "schematron" || issue.Rule is null || profile is null ||
            !RuleCatalogue.Rules.TryGetValue(issue.Rule, out var guide)) return null;
        var id = profile.SpecificationId;
        if (id != "urn:cen.eu:en16931:2017" && !id.StartsWith("urn:cen.eu:en16931:2017#", StringComparison.Ordinal) &&
            !id.StartsWith("urn:factur-x.eu:1p0:", StringComparison.Ordinal) &&
            !id.StartsWith("urn:zugferd.de:", StringComparison.Ordinal)) return null;
        bool german = language.Equals("de", StringComparison.OrdinalIgnoreCase) ||
                      language.StartsWith("de-", StringComparison.OrdinalIgnoreCase);
        var path = profile.Syntax == InvoiceSyntax.CrossIndustryInvoice ? guide.Cii : guide.Ubl;
        string field = issue.Rule switch
        {
            "BR-06" => "Seller name",
            "BR-CO-10" => "Sum of invoice line net amounts",
            "BR-CO-15" => "Invoice total amount with VAT",
            _ => path ?? issue.Location ?? issue.Rule
        };
        return new(issue.Rule, guide.Term ?? "", field, german ? guide.GermanFix : guide.Fix, issue.Location)
        {
            BusinessGroup = guide.Group, FieldPath = path, Cause = german ? guide.German : guide.English,
            Source = guide.Source
        };
    }

    public static IEnumerable<DiagnosticAdvice> Report(Result result, string language = "en") =>
        result.Issues.Select(issue => Find(issue, result.Profile, language)).OfType<DiagnosticAdvice>();
}
