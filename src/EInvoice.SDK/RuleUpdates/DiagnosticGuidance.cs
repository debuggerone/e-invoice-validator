// Provides deliberately limited business guidance for well-known validation rules.

using EInvoice.Validation;

namespace EInvoice.SDK.RuleUpdates;

public sealed record DiagnosticAdvice(string Rule, string BusinessTerm, string Field, string Hint, string? Location);

/// <summary>Returns guidance only for rules with an explicitly maintained mapping.</summary>
public static class DiagnosticGuidance
{
    public static DiagnosticAdvice? Find(Issue issue, ProfileIdentity? profile)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Stage != "schematron" || profile is null ||
            !(profile.SpecificationId == "urn:cen.eu:en16931:2017" ||
              profile.SpecificationId.StartsWith("urn:cen.eu:en16931:2017#", StringComparison.Ordinal)))
            return null;
        (string Term, string Field, string Hint)? detail = issue.Rule switch
        {
            "BR-06" => ("BT-27", "Seller name", "Supply the seller's legal name in the seller party."),
            "BR-CO-10" => ("BT-106", "Sum of invoice line net amounts", "Set the line net total to the sum of all invoice line net amounts."),
            "BR-CO-15" => ("BT-112", "Invoice total amount with VAT", "Set the total with VAT to the tax-exclusive total plus the VAT total."),
            _ => null
        };
        return detail is { } mapped ? new DiagnosticAdvice(issue.Rule!, mapped.Term, mapped.Field, mapped.Hint, issue.Location) : null;
    }
}
