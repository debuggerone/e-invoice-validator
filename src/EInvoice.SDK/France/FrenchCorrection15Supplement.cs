// Checks the contextual negative-document cases in AFNOR 1.5 section 4.4.4.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Business purpose of a negative invoice, supplied by the invoice operator.</summary>
public enum FrenchNegativeInvoicePurpose { Unknown, BillingCalculation, Cancellation }

/// <summary>
/// Caller-verified facts about an actual cancellation target. The identifier and date must match a
/// reference in the submitted invoice. SellerMatches must be established from authoritative records.
/// </summary>
public sealed record FrenchCorrectionPriorDocument(string InvoiceId, DateOnly IssueDate, bool SellerMatches,
    string DocumentType, decimal GrossAmount, bool? NegativeLinesOutweighPositiveLines)
{
    /// <summary>Digest of the prior XML when the facts were derived from a supplied document.</summary>
    public string? SourceSha256 { get; init; }
}

/// <summary>Caller-verified cancellation facts for one root GROUP line.</summary>
public sealed record FrenchCorrectionGroupEvidence(string LineId, decimal? GrossAmount,
    bool AllCancellationTargetsProvided, IReadOnlyList<FrenchCorrectionPriorDocument> CancellationTargets)
{
    /// <summary>Whether a nonnegative credit group cancels prior documents; null means unknown.</summary>
    public bool? IsCreditCancellation { get; init; }
    /// <summary>Business purpose of a negative invoice group, independently established by the caller.</summary>
    public FrenchNegativeInvoicePurpose NegativeInvoicePurpose { get; init; }
    /// <summary>Whether the invoice-level billing period applies to this group; null means unknown.</summary>
    public bool? HeaderPeriodApplies { get; init; }
    /// <summary>Whether an invoice-level prior reference applies to this group; null means unknown.</summary>
    public bool? HeaderReferenceApplies { get; init; }
}

/// <summary>
/// Evidence for a particular input byte sequence. The caller authenticates the source of all facts;
/// the hash binds them to the invoice but does not authenticate either the invoice or the evidence.
/// </summary>
public sealed record FrenchCorrection15Evidence(string InputSha256, FrenchNegativeInvoicePurpose NegativeInvoicePurpose,
    IReadOnlyList<FrenchCorrectionPriorDocument> CancellationTargets)
{
    /// <summary>The caller confirms that the list contains every document cancelled by this credit.</summary>
    public bool AllCancellationTargetsProvided { get; init; }
    /// <summary>Whether a nonnegative credit cancels prior documents; null means unknown.</summary>
    public bool? IsCreditCancellation { get; init; }
    /// <summary>Facts and, where UBL has no mapped gross amount, an authenticated gross amount per group line ID.</summary>
    public IReadOnlyList<FrenchCorrectionGroupEvidence> Groups { get; init; } = [];
    /// <summary>Optional caller-verified line correspondence and prior XML for selected amount-sign comparisons.</summary>
    public FrenchCorrectionAmountEvidence15? AmountEvidence { get; init; }
    /// <summary>Additional prior documents for the same credit or selected groups, with disjoint line correspondences per group.</summary>
    public IReadOnlyList<FrenchCorrectionAmountEvidence15> AdditionalAmountEvidence { get; init; } = [];
}

/// <summary>Checks selected negative-invoice and credit-cancellation cases, not full invoice conformance.</summary>
public static class FrenchCorrection15Supplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> CreditTypes = new(StringComparer.Ordinal) { "261", "262", "381", "396", "502", "503" };
    private const string Rule = "AFNOR-1.5-4.4.4";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchCorrection15Evidence? evidence = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
            var snapshot = (byte[])xml.Clone();
            var hash = Convert.ToHexString(SHA256.HashData(snapshot));
            if (evidence is not null && (!string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) ||
                evidence.CancellationTargets is null || evidence.CancellationTargets.Count > 10000 ||
                evidence.Groups is null || evidence.Groups.Count > 10000 ||
                !Enum.IsDefined(evidence.NegativeInvoicePurpose))) return Incomplete();
            if (evidence is not null)
            {
                long targetCount = evidence.CancellationTargets.Count;
                foreach (var group in evidence.Groups)
                {
                    if (group?.CancellationTargets is null) return Incomplete();
                    targetCount += group.CancellationTargets.Count;
                    if (targetCount > 10000) return Incomplete();
                }
            }
            var root = FrenchBoundedXml.Load(snapshot);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var invoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var credit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !invoice && !credit) return Incomplete();
            var transaction = cii ? One(root, Cii + "SupplyChainTradeTransaction") : null;
            var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
            var type = cii ? Text(One(One(root, Cii + "ExchangedDocument"), Ram + "TypeCode")) :
                Text(One(root, Cbc + (invoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")));
            if (type is null || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(type)) return Incomplete();
            var total = cii ? One(One(settlement, Ram + "SpecifiedTradeSettlementHeaderMonetarySummation"), Ram + "GrandTotalAmount") :
                One(One(root, Cac + "LegalMonetaryTotal"), Cbc + "TaxInclusiveAmount");
            var currency = cii ? Text(One(settlement, Ram + "InvoiceCurrencyCode")) : Text(One(root, Cbc + "DocumentCurrencyCode"));
            if (!CompatibleCurrency(total, currency) || !Amount(total, out var gross)) return Incomplete();
            var process = cii ? Text(One(One(One(root, Cii + "ExchangedDocumentContext"), Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID")) :
                Text(One(root, Cbc + "ProfileID"));
            if (process is "S8" or "B8" or "M8" or "S9" or "B9" or "M9") return CheckGroups(snapshot, root, transaction, cii, type, evidence);
            if (!CreditTypes.Contains(type))
            {
                if (gross >= 0) return new(true, []);
                if (evidence is null || evidence.NegativeInvoicePurpose == FrenchNegativeInvoicePurpose.Unknown) return Incomplete();
                return CheckNegativeInvoice(root, transaction, settlement, cii, evidence.NegativeInvoicePurpose, currency);
            }
            if (gross >= 0)
            {
                if (evidence?.IsCreditCancellation is null) return Incomplete();
                if (evidence.IsCreditCancellation == false) return new(true, []);
                if (gross == 0) return Incomplete();
            }
            if (evidence is null || !evidence.AllCancellationTargetsProvided || evidence.CancellationTargets.Count == 0) return Incomplete();
            var references = ReadReferences(root, transaction, settlement, cii);
            return CheckTargets(references, evidence.CancellationTargets, gross < 0);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException or OverflowException) { return Incomplete(); }
    }

    /// <summary>Checks amount evidence only when it agrees with the enclosing cancellation facts.</summary>
    public static FrenchInvoice15BusinessResult CheckAmountEvidence(byte[] xml, FrenchCorrection15Evidence evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        try
        {
            var amounts = evidence.AmountEvidence;
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes || amounts?.PriorInvoiceXml is null || evidence.AdditionalAmountEvidence is null ||
                evidence.AdditionalAmountEvidence.Count > 999) return Incomplete();
            var snapshot = (byte[])xml.Clone();
            if (!string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            var allAmountEvidence = new[] { amounts }.Concat(evidence.AdditionalAmountEvidence).ToArray();
            if (allAmountEvidence.Any(item => item?.PriorInvoiceXml is null) ||
                allAmountEvidence.Sum(item => (long)item.PriorInvoiceXml.Length) > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
            var groupIds = allAmountEvidence.Select(item => item.GroupLineId).Distinct(StringComparer.Ordinal).ToArray();
            if (groupIds.Length > 1)
            {
                // Each selected root group has its own cancellation target set and line matches.
                // Ordinary invoice evidence cannot be combined with group-specific evidence.
                if (groupIds.Any(id => string.IsNullOrWhiteSpace(id))) return Incomplete();
                var findings = new List<Issue>();
                var complete = true;
                foreach (var groupId in groupIds)
                {
                    var groupAmounts = allAmountEvidence.Where(item => item.GroupLineId == groupId).ToArray();
                    var groupResult = CheckAmountEvidence(snapshot, evidence with
                    {
                        AmountEvidence = groupAmounts[0],
                        AdditionalAmountEvidence = groupAmounts.Skip(1).ToArray()
                    });
                    complete &= groupResult.Complete;
                    foreach (var issue in groupResult.Issues)
                    {
                        if (findings.Count < 999) findings.Add(issue);
                        else
                        {
                            complete = false;
                            if (issue.Severity == "error" && !findings.Any(i => i.Severity == "error")) findings[998] = issue;
                        }
                    }
                }
                return new(complete, findings.AsReadOnly());
            }
            IReadOnlyList<FrenchCorrectionPriorDocument>? targets;
            bool allTargets;
            bool? isCancellation;
            if (amounts.GroupLineId is null)
            {
                targets = evidence.CancellationTargets;
                allTargets = evidence.AllCancellationTargetsProvided;
                isCancellation = evidence.IsCreditCancellation;
            }
            else
            {
                var group = evidence.Groups?.Where(g => g is not null && g.LineId == amounts.GroupLineId).Take(2).ToArray() ?? [];
                if (group.Length != 1) return Incomplete();
                targets = group[0].CancellationTargets;
                allTargets = group[0].AllCancellationTargetsProvided;
                isCancellation = group[0].IsCreditCancellation;
                if (group[0].GrossAmount is decimal expected && amounts.GroupGrossAmount is decimal supplied && expected != supplied) return Incomplete();
            }
            var inputItems = new[] { amounts }.Concat(evidence.AdditionalAmountEvidence).ToArray();
            if (isCancellation == false || !allTargets || targets is null || targets.Count != inputItems.Length || targets.Count > 1000) return Incomplete();
            var targetByKey = new Dictionary<(string, DateOnly), FrenchCorrectionPriorDocument>();
            foreach (var target in targets)
                if (target is null || string.IsNullOrWhiteSpace(target.InvoiceId) || !target.SellerMatches || !targetByKey.TryAdd((target.InvoiceId, target.IssueDate), target)) return Incomplete();
            long priorSize = 0;
            var bound = new List<FrenchCorrectionAmountEvidence15>(inputItems.Length);
            var seen = new HashSet<(string, DateOnly)>();
            foreach (var item in inputItems)
            {
                if (item?.PriorInvoiceXml is null || item.GroupLineId != amounts.GroupLineId || item.GroupGrossAmount != amounts.GroupGrossAmount) return Incomplete();
                priorSize += item.PriorInvoiceXml.Length;
                if (priorSize > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
                var priorSnapshot = (byte[])item.PriorInvoiceXml.Clone();
                var prior = FrenchCorrectionPriorDocumentReader.Read(priorSnapshot, sellerMatches: item.SellerMatches);
                if (!seen.Add((prior.InvoiceId, prior.IssueDate)) || !targetByKey.TryGetValue((prior.InvoiceId, prior.IssueDate), out var target) ||
                    !prior.SellerMatches || prior.DocumentType != target.DocumentType || prior.GrossAmount != target.GrossAmount ||
                    (target.SourceSha256 is not null && !string.Equals(target.SourceSha256, prior.SourceSha256, StringComparison.OrdinalIgnoreCase)) ||
                    (target.NegativeLinesOutweighPositiveLines is bool expectedLines && prior.NegativeLinesOutweighPositiveLines is bool actualLines && expectedLines != actualLines)) return Incomplete();
                bound.Add(item with { PriorInvoiceXml = priorSnapshot });
            }
            return FrenchCorrectionAmountComparison15.CheckMany(snapshot, bound);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult CheckTargets(HashSet<(string, DateOnly)> references, IReadOnlyList<FrenchCorrectionPriorDocument> targets, bool negativeCredit)
    {
        var seen = new HashSet<(string, DateOnly)>();
        var positiveTarget = false;
        var negativeTarget = false;
        foreach (var target in targets)
        {
            if (target is null || string.IsNullOrWhiteSpace(target.InvoiceId) || target.InvoiceId.Length > 256 ||
                !seen.Add((target.InvoiceId, target.IssueDate)) || !target.SellerMatches ||
                !references.Contains((target.InvoiceId, target.IssueDate)) ||
                (target.SourceSha256 is not null && (target.SourceSha256.Length != 64 || !target.SourceSha256.All(char.IsAsciiHexDigit))) ||
                !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(target.DocumentType)) return Incomplete();
            if (negativeCredit)
            {
                if (CreditTypes.Contains(target.DocumentType) || target.GrossAmount >= 0 || target.NegativeLinesOutweighPositiveLines == false)
                    return Failure("A negative credit may only cancel a negative invoice whose negative lines outweigh its positive lines.");
                if (target.NegativeLinesOutweighPositiveLines is null) return Incomplete();
            }
            else
            {
                if (CreditTypes.Contains(target.DocumentType) || target.GrossAmount == 0) return Incomplete();
                positiveTarget |= target.GrossAmount > 0;
                negativeTarget |= target.GrossAmount < 0;
            }
        }
        if (!negativeCredit && negativeTarget)
            return positiveTarget ? Incomplete() : Failure("A credit and the invoice it cancels must have the same gross amount sign.");
        return new(true, []);
    }

    private static FrenchInvoice15BusinessResult CheckGroups(byte[] xml, XElement root, XElement? transaction, bool cii, string type, FrenchCorrection15Evidence? evidence)
    {
        var rawLines = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray() :
            root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Take(10001).ToArray();
        if (rawLines.Length is 0 or > 10000) return Incomplete();
        ValidateGroupInputs(root, transaction, cii);
        var lines = French15ExtendedReader.Read(xml).Lines;
        if (lines.Count is 0 or > 10000 || lines.Any(l => string.IsNullOrWhiteSpace(l.LineId)) ||
            lines.Select(l => l.LineId!).Distinct(StringComparer.Ordinal).Count() != lines.Count) return Incomplete();
        var groups = lines.Where(l => l.LineSubtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentLineId)).ToArray();
        if (groups.Length == 0) return Incomplete();
        var groupIds = groups.Select(g => g.LineId!).ToHashSet(StringComparer.Ordinal);
        var invoiceCurrency = cii ? Text(One(One(transaction, Ram + "ApplicableHeaderTradeSettlement"), Ram + "InvoiceCurrencyCode")) : Text(One(root, Cbc + "DocumentCurrencyCode"));
        if (rawLines.Length != lines.Count) return Incomplete();
        var (hasHeaderTax, groupTax) = ReadGroupTaxBreakdowns(root, transaction, cii, groups, invoiceCurrency);
        var lineById = lines.ToDictionary(l => l.LineId!, StringComparer.Ordinal);
        var groupDetails = groups.ToDictionary(g => g.LineId!, _ => new List<(XElement Raw, French15ExtendedLine Mapped)>(), StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.LineSubtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) return Incomplete();
            if (groupIds.Contains(line.LineId!)) continue;
            var parent = line.ParentLineId;
            var visited = new HashSet<string>(StringComparer.Ordinal) { line.LineId! };
            while (!string.IsNullOrWhiteSpace(parent) && !groupIds.Contains(parent))
            {
                if (visited.Count >= 128 || !visited.Add(parent) || !lineById.TryGetValue(parent, out var parentLine)) return Incomplete();
                parent = parentLine.ParentLineId;
            }
            if (string.IsNullOrWhiteSpace(parent) || !groupIds.Contains(parent)) return Incomplete();
            if (line.LineSubtype is null or "DETAIL") groupDetails[parent].Add((rawLines[i], line));
        }
        var supplied = new Dictionary<string, FrenchCorrectionGroupEvidence>(StringComparer.Ordinal);
        if (evidence is not null)
        {
            foreach (var item in evidence.Groups)
                if (item is null || string.IsNullOrWhiteSpace(item.LineId) || item.CancellationTargets is null || item.CancellationTargets.Count > 10000 || !Enum.IsDefined(item.NegativeInvoicePurpose) ||
                    !supplied.TryAdd(item.LineId, item)) return Incomplete();
            if (supplied.Keys.Any(id => !groupIds.Contains(id))) return Incomplete();
        }
        // An unknown group must not hide a violation established for another group.
        var findings = new List<Issue>();
        var complete = true;
        foreach (var group in groups)
        {
            FrenchInvoice15BusinessResult result;
            try { result = CheckGroup(group); }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException or OverflowException) { result = Incomplete(); }
            complete &= result.Complete;
            foreach (var issue in result.Issues)
            {
                if (findings.Count < 999) findings.Add(issue);
                else
                {
                    complete = false;
                    if (issue.Severity == "error" && !findings.Any(i => i.Severity == "error")) findings[998] = issue;
                }
            }
        }
        return new(complete, findings.AsReadOnly());

        FrenchInvoice15BusinessResult CheckGroup(French15ExtendedLine group)
        {
            supplied.TryGetValue(group.LineId!, out var groupEvidence);
            decimal gross;
            if (cii)
            {
                if (group.LineGrossAmounts.Count != 1 || !decimal.TryParse(group.LineGrossAmounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out gross) ||
                    !FrenchCdar15Supplement.ValidAmount(group.LineGrossAmounts[0].Value) ||
                    (group.LineGrossAmounts[0].Currency is string declared && (invoiceCurrency is null || declared != invoiceCurrency)) ||
                    (groupEvidence?.GrossAmount is decimal suppliedGross && suppliedGross != gross)) return Incomplete();
            }
            else if (groupEvidence?.GrossAmount is decimal ublGross) gross = ublGross;
            else return Incomplete();
            if (!CreditTypes.Contains(type))
            {
                if (gross < 0)
                {
                    var negativeGroup = CheckNegativeGroup(root, transaction, cii, group, groupDetails[group.LineId!], groupEvidence, invoiceCurrency, hasHeaderTax, groupTax);
                    return negativeGroup;
                }
                return new(true, []);
            }
            if (gross >= 0)
            {
                if (groupEvidence?.IsCreditCancellation is null) return Incomplete();
                if (groupEvidence.IsCreditCancellation == false) return new(true, []);
                if (gross == 0) return Incomplete();
            }
            if (groupEvidence is null || !groupEvidence.AllCancellationTargetsProvided || groupEvidence.CancellationTargets.Count == 0) return Incomplete();
            var references = new HashSet<(string, DateOnly)>();
            foreach (var reference in group.PriorInvoiceReferences)
            {
                if (string.IsNullOrWhiteSpace(reference.Id) || reference.IssueDate is null || (cii && reference.DateFormat != "102") ||
                    !TryReadReferenceDate(reference.IssueDate, cii, out var date)) return Incomplete();
                references.Add((reference.Id, date));
            }
            var result = CheckTargets(references, groupEvidence.CancellationTargets, gross < 0);
            return result;
        }
    }

    private static FrenchInvoice15BusinessResult CheckNegativeGroup(XElement root, XElement? transaction, bool cii,
        French15ExtendedLine group, IReadOnlyList<(XElement Raw, French15ExtendedLine Mapped)> lines, FrenchCorrectionGroupEvidence? evidence, string? currency,
        bool hasHeaderTax, IReadOnlyDictionary<string, IReadOnlyList<(decimal Basis, decimal Tax)>>? groupTax)
    {
        if (evidence is null || evidence.NegativeInvoicePurpose == FrenchNegativeInvoicePurpose.Unknown || lines.Count == 0) return Incomplete();
        decimal positive = 0m, negative = 0m;
        var allNegative = true;
        var quantitiesKnown = true;
        var wrongQuantityOrPrice = false;
        foreach (var (line, _) in lines)
        {
            XElement? amount, quantity, price;
            if (cii)
            {
                var settlement = One(line, Ram + "SpecifiedLineTradeSettlement");
                amount = One(One(settlement, Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "LineTotalAmount");
                quantity = One(One(line, Ram + "SpecifiedLineTradeDelivery"), Ram + "BilledQuantity");
                price = One(One(One(line, Ram + "SpecifiedLineTradeAgreement"), Ram + "NetPriceProductTradePrice"), Ram + "ChargeAmount");
            }
            else
            {
                amount = One(line, Cbc + "LineExtensionAmount");
                quantity = One(line, Cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity"));
                price = One(One(line, Cac + "Price"), Cbc + "PriceAmount");
            }
            if (!CompatibleCurrency(amount, currency) || !Amount(amount, out var lineAmount)) return Incomplete();
            if (lineAmount < 0) negative = checked(negative - lineAmount);
            else { positive = checked(positive + lineAmount); allNegative = false; }
            if (!CompatibleCurrency(price, currency) || !Number(quantity, 4, out var qty) || !Number(price, 6, out var unitPrice)) quantitiesKnown = false;
            else wrongQuantityOrPrice |= qty >= 0 || unitPrice < 0;
        }
        if (negative <= positive) return Incomplete();
        if (evidence.NegativeInvoicePurpose == FrenchNegativeInvoicePurpose.BillingCalculation) return new(true, []);

        var settlementHeader = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
        var headerReference = cii ? (settlementHeader?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Any(r => Text(One(r, Ram + "IssuerAssignedID")) is not null) :
            root.Elements(Cac + "BillingReference").Elements(Cac + "InvoiceDocumentReference").Any(r => Text(One(r, Cbc + "ID")) is not null);
        var lineReference = group.PriorInvoiceReferences.Any(r => !string.IsNullOrWhiteSpace(r.Id)) ||
            lines.Any(l => l.Mapped.PriorInvoiceReferences.Any(r => !string.IsNullOrWhiteSpace(r.Id)));
        var period = cii ? (settlementHeader?.Elements(Ram + "BillingSpecifiedPeriod") ?? []).Any(p => p.Elements().Where(x => x.Name == Ram + "StartDateTime" || x.Name == Ram + "EndDateTime").Any(x => Text(One(x, Udt + "DateTimeString")) is not null)) :
            root.Elements(Cac + "InvoicePeriod").Any(p => p.Elements().Any(x => (x.Name == Cbc + "StartDate" || x.Name == Cbc + "EndDate") && Text(x) is not null));
        var applicableHeaderReference = headerReference && evidence.HeaderReferenceApplies == true;
        var applicablePeriod = period && evidence.HeaderPeriodApplies == true;
        if (!lineReference && !applicableHeaderReference && !applicablePeriod &&
            ((headerReference && evidence.HeaderReferenceApplies is null) || (period && evidence.HeaderPeriodApplies is null))) return Incomplete();
        if (!lineReference && !applicableHeaderReference && !applicablePeriod)
            return Failure("A negative cancellation group must refer to an invoice or an applicable billing period.");
        if (!allNegative) return new(true, []);
        if (!quantitiesKnown) return Incomplete();
        if (wrongQuantityOrPrice) return Failure("Negative cancellation lines use negative quantities and nonnegative unit prices.");
        foreach (var (line, _) in lines)
        {
            var adjustments = cii ? (One(line, Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []) : line.Elements(Cac + "AllowanceCharge");
            foreach (var adjustment in adjustments)
            {
                var field = One(adjustment, cii ? Ram + "ActualAmount" : Cbc + "Amount");
                if (!CompatibleCurrency(field, currency) || !Amount(field, out var amount)) return Incomplete();
                if (amount > 0) return Failure("Adjustments on negative cancellation lines use nonpositive amounts.");
            }
        }
        foreach (var tax in group.LineTaxAmounts)
        {
            if ((tax.Currency is not null && tax.Currency != currency) || !decimal.TryParse(tax.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || !FrenchCdar15Supplement.ValidAmount(tax.Value)) return Incomplete();
            if (amount > 0) return Failure("The tax amount of a negative cancellation group is nonpositive.");
        }
        if (hasHeaderTax)
        {
            if (groupTax is null || group.AflReferenceIds.Count != 1 || !groupTax.TryGetValue(group.AflReferenceIds[0], out var breakdowns) || breakdowns.Count == 0) return Incomplete();
            if (breakdowns.Any(t => t.Basis > 0 || t.Tax > 0)) return Failure("VAT bases and amounts in a negative cancellation group are nonpositive.");
        }
        // Document-level adjustments require an independently supplied allocation.
        var unallocated = cii ? (settlementHeader?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).Any() ||
            (settlementHeader?.Elements(Ram + "SpecifiedLogisticsServiceCharge") ?? []).Any() : root.Elements(Cac + "AllowanceCharge").Any();
        return unallocated ? Incomplete() : new(true, []);
    }

    private static (bool Present, IReadOnlyDictionary<string, IReadOnlyList<(decimal Basis, decimal Tax)>>? Groups) ReadGroupTaxBreakdowns(
        XElement root, XElement? transaction, bool cii, IReadOnlyList<French15ExtendedLine> groups, string? currency)
    {
        var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
        var headers = cii ? (settlement?.Elements(Ram + "ApplicableTradeTax") ?? []).Take(10001).ToArray() :
            root.Elements(Cac + "TaxTotal").Elements(Cac + "TaxSubtotal").Take(10001).ToArray();
        var present = cii ? headers.Length > 0 : root.Elements(Cac + "TaxTotal").Any();
        if (!present) return (false, null);
        if (headers.Length is 0 or > 10000 || groups.Any(g => g.AflReferenceIds.Count != 1 || string.IsNullOrWhiteSpace(g.AflReferenceIds[0]))) return (true, null);
        var groupIds = groups.Select(g => g.AflReferenceIds[0]).ToArray();
        if (groupIds.Distinct(StringComparer.Ordinal).Count() != groupIds.Length) return (true, null);
        var buckets = groupIds.ToDictionary(id => id, _ => new List<(decimal Basis, decimal Tax)>(), StringComparer.Ordinal);
        foreach (var entry in headers)
        {
            var category = cii ? entry : One(entry, Cac + "TaxCategory");
            var taxType = cii ? Text(One(category, Ram + "TypeCode")) : Text(One(One(category, Cac + "TaxScheme"), Cbc + "ID"));
            if (taxType is null) return (true, null);
            if (taxType != "VAT") continue;
            var reason = cii ? Text(One(category, Ram + "ExemptionReason")) : Text(One(category, Cbc + "TaxExemptionReason"));
            if (reason is null || !reason.StartsWith('#')) return (true, null);
            var end = reason.IndexOf('#', 1);
            if (end <= 1 || !buckets.TryGetValue(reason[1..end], out var bucket)) return (true, null);
            var basis = cii ? One(entry, Ram + "BasisAmount") : One(entry, Cbc + "TaxableAmount");
            var tax = cii ? One(entry, Ram + "CalculatedAmount") : One(entry, Cbc + "TaxAmount");
            if (!CompatibleCurrency(basis, currency) || !CompatibleCurrency(tax, currency) || !Amount(basis, out var baseAmount) || !Amount(tax, out var taxAmount)) return (true, null);
            bucket.Add((baseAmount, taxAmount));
        }
        return (true, buckets.ToDictionary(item => item.Key, item => (IReadOnlyList<(decimal Basis, decimal Tax)>)item.Value.AsReadOnly(), StringComparer.Ordinal));
    }

    internal static void ValidateGroupInputs(XElement root, XElement? transaction, bool cii)
    {
        if (cii)
        {
            foreach (var line in transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
            {
                var document = One(line, Ram + "AssociatedDocumentLineDocument");
                _ = Text(One(document, Ram + "LineID"));
                _ = Text(One(document, Ram + "ParentLineID"));
                _ = Text(One(document, Ram + "LineStatusReasonCode"));
                var settlement = One(line, Ram + "SpecifiedLineTradeSettlement");
                var total = One(settlement, Ram + "SpecifiedTradeSettlementLineMonetarySummation");
                _ = Text(One(total, Ram + "GrandTotalAmount"));
                foreach (var reference in settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? [])
                {
                    _ = Text(One(reference, Ram + "IssuerAssignedID"));
                    _ = Text(One(One(reference, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString"));
                }
            }
        }
        else
        {
            var documentId = Text(One(root, Cbc + "ID"));
            foreach (var line in root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"))
            {
                _ = Text(One(line, Cbc + "ID"));
                foreach (var billing in line.Elements(Cac + "BillingReference"))
                {
                    var reference = One(billing, Cac + "InvoiceDocumentReference");
                    var referenceId = Text(One(reference, Cbc + "ID"));
                    _ = Text(One(reference, Cbc + "IssueDate"));
                    var status = Text(One(reference, Cbc + "DocumentStatusCode"));
                    var parent = One(billing, Cac + "BillingReferenceLine");
                    _ = Text(One(parent, Cbc + "ID"));
                    if ((status is not null || parent is not null) && (documentId is null || referenceId != documentId))
                        throw new InvalidDataException("Ambiguous group reference.");
                }
            }
        }
    }

    private static FrenchInvoice15BusinessResult CheckNegativeInvoice(XElement root, XElement? transaction, XElement? settlement, bool cii, FrenchNegativeInvoicePurpose purpose, string? currency)
    {
        var lines = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray() :
            root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Take(10001).ToArray();
        if (lines.Length is 0 or > 10000) return Incomplete();
        var hasReference = false;
        var wrongQuantityOrPrice = false;
        var allNegative = true;
        var lineDetailsAvailable = true;
        decimal positive = 0m, negative = 0m;
        foreach (var line in lines)
        {
            XElement? amount, quantity, price;
            if (cii)
            {
                var lineDocument = One(line, Ram + "AssociatedDocumentLineDocument");
                var subtype = Text(One(lineDocument, Ram + "LineStatusReasonCode"));
                if (subtype is not (null or "DETAIL") || One(lineDocument, Ram + "ParentLineID") is not null) return Incomplete();
                var lineSettlement = One(line, Ram + "SpecifiedLineTradeSettlement");
                amount = One(One(lineSettlement, Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "LineTotalAmount");
                quantity = One(One(line, Ram + "SpecifiedLineTradeDelivery"), Ram + "BilledQuantity");
                price = One(One(One(line, Ram + "SpecifiedLineTradeAgreement"), Ram + "NetPriceProductTradePrice"), Ram + "ChargeAmount");
                hasReference |= (lineSettlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Any(r => Text(One(r, Ram + "IssuerAssignedID")) is not null);
            }
            else
            {
                if (line.Elements(Cac + "BillingReference").Any(r => r.Element(Cac + "BillingReferenceLine") is not null ||
                    r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode") is not null)) return Incomplete();
                amount = One(line, Cbc + "LineExtensionAmount");
                quantity = One(line, Cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity"));
                price = One(One(line, Cac + "Price"), Cbc + "PriceAmount");
                hasReference |= line.Elements(Cac + "BillingReference").Elements(Cac + "InvoiceDocumentReference").Any(r => Text(One(r, Cbc + "ID")) is not null);
            }
            if (!CompatibleCurrency(amount, currency) || !Amount(amount, out var lineAmount)) return Incomplete();
            if (lineAmount < 0) negative = checked(negative - lineAmount);
            else { positive = checked(positive + lineAmount); allNegative = false; }
            if (!CompatibleCurrency(price, currency) || !Number(quantity, 4, out var qty) || !Number(price, 6, out var unitPrice)) lineDetailsAvailable = false;
            else wrongQuantityOrPrice |= qty >= 0 || unitPrice < 0;
        }
        if (negative <= positive) return Incomplete();
        if (purpose == FrenchNegativeInvoicePurpose.BillingCalculation) return new(true, []);
        hasReference |= cii ? (settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Any(r => Text(One(r, Ram + "IssuerAssignedID")) is not null) :
            root.Elements(Cac + "BillingReference").Elements(Cac + "InvoiceDocumentReference").Any(r => Text(One(r, Cbc + "ID")) is not null);
        var period = cii ? (settlement?.Elements(Ram + "BillingSpecifiedPeriod") ?? []).Any(p => p.Elements().Where(x => x.Name == Ram + "StartDateTime" || x.Name == Ram + "EndDateTime").Any(x => Text(One(x, Udt + "DateTimeString")) is not null)) :
            root.Elements(Cac + "InvoicePeriod").Any(p => p.Elements().Any(x => (x.Name == Cbc + "StartDate" || x.Name == Cbc + "EndDate") && Text(x) is not null));
        if (!hasReference && !period) return Failure("A negative cancellation invoice must refer to an invoice or billing period.");
        // Mixed calculations may include positive lines, quantities, taxes and adjustments.
        if (!allNegative) return new(true, []);
        if (!lineDetailsAvailable) return Incomplete();
        if (wrongQuantityOrPrice) return Failure("A negative cancellation invoice uses negative quantities and nonnegative unit prices.");
        var adjustments = cii ? (settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []).Concat(lines.SelectMany(l => (One(l, Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "SpecifiedTradeAllowanceCharge") ?? []))) :
            root.Elements(Cac + "AllowanceCharge").Concat(lines.SelectMany(l => l.Elements(Cac + "AllowanceCharge")));
        foreach (var adjustment in adjustments)
        {
            var field = One(adjustment, cii ? Ram + "ActualAmount" : Cbc + "Amount");
            if (!CompatibleCurrency(field, currency) || !Amount(field, out var amount)) return Incomplete();
            if (amount > 0) return Failure("Allowances and charges in a negative cancellation invoice use negative amounts.");
        }
        if (cii)
        {
            foreach (var charge in settlement?.Elements(Ram + "SpecifiedLogisticsServiceCharge") ?? [])
            {
                var field = One(charge, Ram + "AppliedAmount");
                if (!CompatibleCurrency(field, currency) || !Amount(field, out var amount)) return Incomplete();
                if (amount > 0) return Failure("Charges in a negative cancellation invoice use negative amounts.");
            }
        }
        var taxAmounts = cii
            ? (settlement?.Elements(Ram + "ApplicableTradeTax") ?? []).SelectMany(t => t.Elements().Where(e => e.Name == Ram + "BasisAmount" || e.Name == Ram + "CalculatedAmount"))
                .Concat((settlement?.Elements(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation") ?? []).SelectMany(t => t.Elements().Where(e => e.Name == Ram + "TaxBasisTotalAmount" || e.Name == Ram + "TaxTotalAmount")))
            : root.Elements(Cac + "TaxTotal").Elements(Cac + "TaxSubtotal").SelectMany(t => t.Elements().Where(e => e.Name == Cbc + "TaxableAmount" || e.Name == Cbc + "TaxAmount"))
                .Concat(root.Elements(Cac + "TaxTotal").Elements(Cbc + "TaxAmount"))
                .Concat(root.Elements(Cac + "LegalMonetaryTotal").Elements(Cbc + "TaxExclusiveAmount"));
        foreach (var field in taxAmounts)
        {
            if (!CompatibleCurrency(field, currency) || !Amount(field, out var amount)) return Incomplete();
            if (amount > 0) return Failure("Tax bases and tax amounts in a negative cancellation invoice use nonpositive amounts.");
        }
        return new(true, []);
    }

    private static bool TryReadReferenceDate(string value, bool cii, out DateOnly date) => cii
        ? DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        : FrenchInvoice15DateSupplement.TryReadUblDate(new XElement("Date", value), out date);

    internal static HashSet<(string, DateOnly)> ReadReferences(XElement root, XElement? transaction, XElement? settlement, bool cii)
    {
        var references = new List<French15PriorInvoiceReference>();
        if (cii)
            references.AddRange((settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Select(r =>
                new French15PriorInvoiceReference(Text(One(r, Ram + "IssuerAssignedID")), Text(One(One(r, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString")),
                    (string?)One(One(r, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString")?.Attribute("format"))));
        else
            references.AddRange(root.Elements(Cac + "BillingReference").Elements(Cac + "InvoiceDocumentReference")
                .Select(r => new French15PriorInvoiceReference(Text(One(r, Cbc + "ID")), Text(One(r, Cbc + "IssueDate")), null)));
        if (cii)
        {
            foreach (var line in transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                references.AddRange((One(line, Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Select(r =>
                    new French15PriorInvoiceReference(Text(One(r, Ram + "IssuerAssignedID")), Text(One(One(r, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString")),
                        (string?)One(One(r, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString")?.Attribute("format"))));
        }
        else
        {
            var documentId = Text(One(root, Cbc + "ID"));
            foreach (var line in root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"))
            foreach (var billing in line.Elements(Cac + "BillingReference"))
            {
                var reference = One(billing, Cac + "InvoiceDocumentReference");
                var metadata = reference?.Element(Cbc + "DocumentStatusCode") is not null || billing.Element(Cac + "BillingReferenceLine") is not null;
                if (metadata)
                {
                    if (documentId is null || Text(One(reference, Cbc + "ID")) != documentId) throw new InvalidDataException("Ambiguous line reference.");
                    continue;
                }
                if (reference is not null) references.Add(new French15PriorInvoiceReference(Text(One(reference, Cbc + "ID")), Text(One(reference, Cbc + "IssueDate")), null));
            }
        }
        var result = new HashSet<(string, DateOnly)>();
        foreach (var reference in references)
        {
            if (string.IsNullOrWhiteSpace(reference.Id) || reference.IssueDate is null || (cii && reference.DateFormat != "102") ||
                !TryReadReferenceDate(reference.IssueDate, cii, out var date))
                throw new InvalidDataException("An invoice reference cannot be bound to evidence.");
            result.Add((reference.Id, date));
        }
        return result;
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (fields.Length > 1) throw new InvalidDataException("Ambiguous field.");
        return fields.SingleOrDefault();
    }

    private static string? Text(XElement? field)
    {
        if (field?.HasElements == true) throw new InvalidDataException("Invalid field.");
        return field is null || string.IsNullOrWhiteSpace(field.Value) ? null : field.Value;
    }

    private static bool Amount(XElement? field, out decimal value) => Number(field, 2, out value);
    private static bool CompatibleCurrency(XElement? field, string? currency) =>
        field?.Attribute("currencyID") is not { } declared || (currency is not null && declared.Value == currency);
    private static bool Number(XElement? field, int fractionDigits, out decimal value)
    {
        value = 0;
        return field is not null && !field.HasElements && FrenchCdar15Supplement.ValidAmount(field.Value, maximumFractionDigits: fractionDigits) &&
            decimal.TryParse(field.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static FrenchInvoice15BusinessResult Failure(string message) => new(true, [new Issue("france-invoice-1.5", "error", message, Rule)]);
    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "Negative-document treatment could not be established from the invoice and supplied evidence.", Rule)]);
}
