// Builds one reporting view per invoice group in a French multi-seller invoice.

namespace EInvoice.SDK.France;

/// <summary>Maps authenticated multi-seller group data to separate reporting views.</summary>
public static class FrenchMultiSeller15Mapping
{
    /// <summary>Splits S8, B8 or M8 group data without asserting full reporting-document conformance.</summary>
    /// <remarks>The caller must authenticate seller details and extract the group, line and tax inputs from the same invoice.</remarks>
    public static IReadOnlyList<FrenchReportingView15> Split(string framework, string invoiceType, FrenchReportingParty15 buyer,
        IReadOnlyDictionary<string, FrenchReportingParty15> sellers, IReadOnlyList<FrenchReportingGroup15> groups,
        IReadOnlyList<FrenchReportingDetail15> details, IReadOnlyList<FrenchReportingTax15> taxes)
    {
        ArgumentNullException.ThrowIfNull(invoiceType);
        ArgumentNullException.ThrowIfNull(buyer);
        ArgumentNullException.ThrowIfNull(sellers);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(taxes);
        if (framework is not ("S8" or "B8" or "M8") || (string.IsNullOrWhiteSpace(buyer.Id) && !buyer.SourceLegalIdentifierMissing) ||
            groups.Count is < 1 or > 10000 || details.Count > 10000 || taxes.Count > 10000 || sellers.Count > 10000)
            throw new InvalidDataException("Invalid multi-seller reporting context.");
        if (invoiceType is "389" or "501" or "500" or "471" or "473" or "261" or "502")
            throw new InvalidDataException("A multi-seller invoice cannot use a self-billed document type.");
        var groupIds = new HashSet<string>(StringComparer.Ordinal);
        var groupsByInvoice = new Dictionary<string, FrenchReportingGroup15>(StringComparer.Ordinal);
        var owners = new Dictionary<string, (string Seller, string Invoice, string? Parent)>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group is null || string.IsNullOrWhiteSpace(group.SellerId) || string.IsNullOrWhiteSpace(group.InvoiceId) ||
                group.InvoiceId.Length >= 35 || group.InvoiceId.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/')) ||
                !groupIds.Add(group.InvoiceId) || !groupsByInvoice.TryAdd(group.InvoiceId, group) || !FrenchInvoice15IdentitySupplement.IsSupportedFramework(group.Framework) ||
                !sellers.TryGetValue(group.SellerId, out var seller) || seller is null || seller.Id != group.SellerId || string.IsNullOrWhiteSpace(group.LineId) ||
                !owners.TryAdd(group.LineId, (group.SellerId, group.InvoiceId, null)))
                throw new InvalidDataException("A multi-seller group or its authenticated seller is missing or ambiguous.");
        }
        long adjustmentCount = 0;
        foreach (var detail in details)
        {
            if (detail is null || string.IsNullOrWhiteSpace(detail.Id) || detail.Charges is null || detail.Allowances is null ||
                detail.LineCharges is null || detail.LineAllowances is null || !groupIds.Contains(detail.InvoiceId) ||
                !groupsByInvoice.TryGetValue(detail.InvoiceId, out var detailGroup) || detailGroup.SellerId != detail.SellerId ||
                !owners.TryAdd(detail.Id, (detail.SellerId, detail.InvoiceId, detail.ParentId)))
                throw new InvalidDataException("A multi-seller detail line is missing, duplicated or assigned to the wrong group.");
            adjustmentCount += (long)detail.Charges.Count + detail.Allowances.Count + detail.LineCharges.Count + detail.LineAllowances.Count;
            if (adjustmentCount > 100_000) throw new InvalidDataException("Too many multi-seller adjustments.");
        }
        foreach (var detail in details)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { detail.Id };
            var parent = detail.ParentId;
            while (parent is not null)
            {
                if (seen.Count >= 128 || !seen.Add(parent) || !owners.TryGetValue(parent, out var owner) ||
                    owner.Seller != detail.SellerId || owner.Invoice != detail.InvoiceId)
                    throw new InvalidDataException("Multi-seller parent references must be acyclic and remain in the same group.");
                parent = owner.Parent;
            }
        }
        var taxesByInvoice = new Dictionary<string, List<FrenchReportingTax15>>(StringComparer.Ordinal);
        foreach (var tax in taxes)
        {
            if (tax is null || tax.ExemptionReason is null || !tax.ExemptionReason.StartsWith('#'))
                throw new InvalidDataException("Every VAT breakdown must identify an invoice group.");
            var end = tax.ExemptionReason.IndexOf('#', 1);
            if (end < 2 || !groupsByInvoice.ContainsKey(tax.ExemptionReason[1..end]))
                throw new InvalidDataException("Every VAT breakdown must identify an invoice group.");
            var key = tax.ExemptionReason[1..end];
            if (!taxesByInvoice.TryGetValue(key, out var items)) taxesByInvoice.Add(key, items = []);
            items.Add(tax);
        }
        var detailsByInvoice = details.GroupBy(detail => detail.InvoiceId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var views = new List<FrenchReportingView15>(groups.Count);
        foreach (var group in groups)
        {
            if (!detailsByInvoice.TryGetValue(group.InvoiceId, out var selected) || selected.Length == 0 ||
                !taxesByInvoice.TryGetValue(group.InvoiceId, out var taxItems) || taxItems.Count == 0)
                throw new InvalidDataException("Each group requires detail lines and VAT breakdowns.");
            var selectedTaxes = taxItems.ToArray();
            views.Add(new FrenchReportingView15(group.InvoiceId, invoiceType, group.Framework, sellers[group.SellerId], buyer, group.VatDueDateCode,
                group.VatAmount, group.AccountingCurrencyVatAmount, group.NetAmount, group.GrossAmount, group.PreviousInvoiceId, group.PreviousInvoiceDate,
                Array.AsReadOnly(selected), Array.AsReadOnly(selectedTaxes))
            {
                HasTaggedGroupTaxBreakdowns = true,
                UnitInvoicePrepaidAmount = group.GrossAmount,
                UnitInvoicePayableAmount = 0m
            });
        }
        return views.AsReadOnly();
    }
}
