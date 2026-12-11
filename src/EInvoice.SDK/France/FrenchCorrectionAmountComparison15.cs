// Compares corresponding credit and prior-invoice amount signs using caller-verified line matches.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A caller-verified correspondence between one credit line and an original invoice line.</summary>
public sealed record FrenchCorrectionLineMatch15(string CreditLineId, string PriorLineId);

/// <summary>
/// Evidence for one prior invoice in a complete set of cancellation targets. The caller authenticates
/// the prior invoice and seller and line correspondences; hashes only bind the supplied bytes.
/// </summary>
public sealed record FrenchCorrectionAmountEvidence15(string InputSha256, string PriorSha256, byte[] PriorInvoiceXml,
    bool SellerMatches, bool AllCancellationTargetsProvided, bool AllCreditLinesMatched, IReadOnlyList<FrenchCorrectionLineMatch15> LineMatches)
{
    /// <summary>Root GROUP line to compare; null selects an ordinary invoice.</summary>
    public string? GroupLineId { get; init; }
    /// <summary>Caller-authenticated UBL GROUP gross amount, which has no assigned UBL 2.1 mapping.</summary>
    public decimal? GroupGrossAmount { get; init; }
}

/// <summary>Checks signs of mapped corresponding lines and selected footer totals, without asserting full document conformance.</summary>
public static class FrenchCorrectionAmountComparison15
{
    private const string Rule = "AFNOR-1.5-4.4.4";
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> CreditTypes = new(StringComparer.Ordinal) { "261", "262", "381", "396", "502", "503" };
    private sealed record Amounts(string Currency, IReadOnlyDictionary<string, decimal> Lines, IReadOnlyDictionary<string, decimal> Totals, bool TotalsComplete = true);

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchCorrectionAmountEvidence15? evidence) =>
        CheckMany(xml, evidence is null ? [] : [evidence]);

    /// <summary>Checks the union of line matches across all independently authenticated cancellation targets.</summary>
    public static FrenchInvoice15BusinessResult CheckMany(byte[] xml, IReadOnlyList<FrenchCorrectionAmountEvidence15> evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        try
        {
            if (xml.Length > FrenchBoundedXml.Limits.MaxBytes || evidence.Count is 0 or > 1000 || evidence[0] is null) return Incomplete();
            var current = (byte[])xml.Clone();
            var currentHash = Convert.ToHexString(SHA256.HashData(current));
            var first = evidence[0];
            var root = FrenchBoundedXml.Load(current);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCreditNote = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !isInvoice && !isCreditNote) return Incomplete();
            var transaction = cii ? One(root, Cii + "SupplyChainTradeTransaction") : null;
            var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
            var type = cii ? Text(One(One(root, Cii + "ExchangedDocument"), Ram + "TypeCode")) :
                Text(One(root, Cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")));
            if (type is null || !CreditTypes.Contains(type)) return Incomplete();
            HashSet<(string, DateOnly)> references;
            Amounts creditAmounts;
            if (first.GroupLineId is not null)
                (creditAmounts, references) = ReadGroupAmounts(current, root, transaction, settlement, cii, first);
            else
            {
                references = FrenchCorrection15Supplement.ReadReferences(root, transaction, settlement, cii);
                creditAmounts = ReadAmounts(root);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var seenPrior = new HashSet<(string, DateOnly)>();
            long totalPriorBytes = 0;
            var mismatches = 0;
            var footerSigns = creditAmounts.Totals.Keys.ToDictionary(key => key, _ => new HashSet<int>(), StringComparer.Ordinal);
            var missingFooter = false;
            foreach (var item in evidence)
            {
                if (item?.PriorInvoiceXml is null || !item.SellerMatches || !item.AllCancellationTargetsProvided || !item.AllCreditLinesMatched ||
                    item.LineMatches is null || item.LineMatches.Count > 10000 || item.GroupLineId != first.GroupLineId ||
                    item.GroupGrossAmount != first.GroupGrossAmount || !string.Equals(item.InputSha256, currentHash, StringComparison.OrdinalIgnoreCase)) return Incomplete();
                totalPriorBytes += item.PriorInvoiceXml.Length;
                if (totalPriorBytes > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
                var prior = (byte[])item.PriorInvoiceXml.Clone();
                if (!string.Equals(item.PriorSha256, Convert.ToHexString(SHA256.HashData(prior)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
                var priorFacts = FrenchCorrectionPriorDocumentReader.Read(prior, sellerMatches: true);
                if (CreditTypes.Contains(priorFacts.DocumentType) || !seenPrior.Add((priorFacts.InvoiceId, priorFacts.IssueDate)) ||
                    !references.Contains((priorFacts.InvoiceId, priorFacts.IssueDate))) return Incomplete();
                var priorAmounts = ReadAmounts(FrenchBoundedXml.Load(prior));
                if (creditAmounts.Currency != priorAmounts.Currency) return Incomplete();
                foreach (var match in item.LineMatches)
                {
                    if (match is null || string.IsNullOrWhiteSpace(match.CreditLineId) || string.IsNullOrWhiteSpace(match.PriorLineId) ||
                        !seen.Add(match.CreditLineId) || !creditAmounts.Lines.TryGetValue(match.CreditLineId, out var creditAmount) ||
                        !priorAmounts.Lines.TryGetValue(match.PriorLineId, out var priorAmount)) return Incomplete();
                    if (Opposite(creditAmount, priorAmount)) mismatches++;
                }
                foreach (var pair in creditAmounts.Totals)
                {
                    if (priorAmounts.Totals.TryGetValue(pair.Key, out var previous))
                        footerSigns[pair.Key].Add(Math.Sign(previous));
                    else if (evidence.Count > 1) missingFooter = true;
                }
            }
            if (seen.Count != creditAmounts.Lines.Count) return Incomplete();
            var ambiguousFooter = missingFooter || !creditAmounts.TotalsComplete;
            foreach (var pair in creditAmounts.Totals)
            {
                var signs = footerSigns[pair.Key].Where(sign => sign != 0).ToArray();
                if (signs.Length > 1) { ambiguousFooter = true; continue; }
                if (signs.Length == 1 && pair.Value != 0 && Math.Sign(pair.Value) != signs[0]) mismatches++;
            }
            var issues = new List<Issue>();
            if (mismatches > 0) issues.Add(new Issue("france-invoice-1.5", "error", "A matched credit line or footer total has the opposite sign to its prior invoice amount.", Rule));
            if (ambiguousFooter) issues.Add(new Issue("france-invoice-1.5", "information", "A credit footer or group total cannot be compared unambiguously with the supplied prior invoices.", Rule));
            return new(!ambiguousFooter, issues);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException or OverflowException) { return Incomplete(); }
    }

    private static (Amounts Amounts, HashSet<(string, DateOnly)> References) ReadGroupAmounts(byte[] xml, XElement root,
        XElement? transaction, XElement? settlement, bool cii, FrenchCorrectionAmountEvidence15 evidence)
    {
        var process = cii ? Text(One(One(One(root, Cii + "ExchangedDocumentContext"), Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID")) : Text(One(root, Cbc + "ProfileID"));
        if (process is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9")) throw new InvalidDataException("A grouped process is required.");
        var currency = Text(cii ? One(settlement, Ram + "InvoiceCurrencyCode") : One(root, Cbc + "DocumentCurrencyCode"));
        var groupId = evidence.GroupLineId;
        if (currency is null || string.IsNullOrWhiteSpace(groupId)) throw new InvalidDataException("A group and invoice currency are required.");
        var raw = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray() :
            root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Take(10001).ToArray();
        if (raw.Length is 0 or > 10000) throw new InvalidDataException("Group lines exceed their limit.");
        FrenchCorrection15Supplement.ValidateGroupInputs(root, transaction, cii);
        var mapped = French15ExtendedReader.Read(xml).Lines;
        if (mapped.Count is 0 or > 10000 || raw.Length != mapped.Count || mapped.Any(x => string.IsNullOrWhiteSpace(x.LineId)) ||
            mapped.Select(x => x.LineId!).Distinct(StringComparer.Ordinal).Count() != mapped.Count) throw new InvalidDataException("Group lines are ambiguous.");
        var byId = mapped.ToDictionary(x => x.LineId!, StringComparer.Ordinal);
        if (!byId.TryGetValue(groupId, out var group) || group.LineSubtype != "GROUP" || !string.IsNullOrWhiteSpace(group.ParentLineId))
            throw new InvalidDataException("The selected line is not a root group.");
        var totals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var totalsComplete = true;
        // Missing or ambiguous group totals do not invalidate independently bound detail lines.
        var tax = group.LineTaxAmounts.Where(t => t.Currency == currency).ToArray();
        var taxCurrencyAmbiguous = group.LineTaxAmounts.Count > 1 && group.LineTaxAmounts.Any(t => t.Currency is null);
        if (tax.Length == 0 && group.LineTaxAmounts.Count == 1 && group.LineTaxAmounts[0].Currency is null) tax = [group.LineTaxAmounts[0]];
        if (!taxCurrencyAmbiguous && tax.Length == 1 && FrenchCdar15Supplement.ValidAmount(tax[0].Value) &&
            decimal.TryParse(tax[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var taxValue))
            totals.Add("BT-110", taxValue);
        else totalsComplete = false;
        if (cii)
        {
            if (group.LineGrossAmounts.Count == 1 && (group.LineGrossAmounts[0].Currency is not string declared || declared == currency) &&
                FrenchCdar15Supplement.ValidAmount(group.LineGrossAmounts[0].Value) && decimal.TryParse(group.LineGrossAmounts[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var ciiGross) &&
                (evidence.GroupGrossAmount is not decimal supplied || supplied == ciiGross)) totals.Add("BT-112", ciiGross);
            else totalsComplete = false;
        }
        else if (evidence.GroupGrossAmount is decimal ublGross) totals.Add("BT-112", ublGross);
        else totalsComplete = false;
        var lines = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var refs = new HashSet<(string, DateOnly)>();
        void AddReferences(IEnumerable<French15PriorInvoiceReference> items)
        {
            foreach (var reference in items)
            {
                if (string.IsNullOrWhiteSpace(reference.Id) || reference.IssueDate is null || (cii && reference.DateFormat != "102") ||
                    !DateOnly.TryParseExact(reference.IssueDate, cii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw new InvalidDataException("A group reference is ambiguous.");
                refs.Add((reference.Id, date));
            }
        }
        AddReferences(group.PriorInvoiceReferences);
        for (var index = 0; index < mapped.Count; index++)
        {
            var line = mapped[index];
            if (line.LineSubtype is not (null or "DETAIL" or "GROUP" or "INFORMATION")) throw new InvalidDataException("Unknown line subtype.");
            if (line.LineSubtype == "GROUP" && string.IsNullOrWhiteSpace(line.ParentLineId)) continue;
            var parent = line.ParentLineId;
            var visited = new HashSet<string>(StringComparer.Ordinal) { line.LineId! };
            French15ExtendedLine? rootGroup = null;
            while (!string.IsNullOrWhiteSpace(parent))
            {
                if (visited.Count >= 128 || !visited.Add(parent) || !byId.TryGetValue(parent, out var parentLine)) throw new InvalidDataException("Invalid group hierarchy.");
                if (parentLine.LineSubtype == "GROUP" && string.IsNullOrWhiteSpace(parentLine.ParentLineId)) { rootGroup = parentLine; break; }
                parent = parentLine.ParentLineId;
            }
            if (rootGroup is null) throw new InvalidDataException("A line cannot be assigned to a root group.");
            if (rootGroup.LineId != group.LineId || line.LineSubtype is not (null or "DETAIL")) continue;
            var field = cii ? One(One(One(raw[index], Ram + "SpecifiedLineTradeSettlement"), Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "LineTotalAmount") : One(raw[index], Cbc + "LineExtensionAmount");
            lines.Add(line.LineId!, Number(field, currency));
            AddReferences(line.PriorInvoiceReferences);
        }
        if (lines.Count == 0) throw new InvalidDataException("The selected group has no detail lines.");
        return (new Amounts(currency, lines, totals, totalsComplete), refs);
    }

    private static Amounts ReadAmounts(XElement root)
    {
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        if (!cii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) throw new InvalidDataException("Unsupported invoice syntax.");
        var transaction = cii ? One(root, Cii + "SupplyChainTradeTransaction") : null;
        var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
        var process = cii ? Text(One(One(One(root, Cii + "ExchangedDocumentContext"), Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID")) : Text(One(root, Cbc + "ProfileID"));
        if (process is "S8" or "B8" or "M8" or "S9" or "B9" or "M9") throw new InvalidDataException("Grouped amounts require group-specific comparison evidence.");
        var currency = Text(cii ? One(settlement, Ram + "InvoiceCurrencyCode") : One(root, Cbc + "DocumentCurrencyCode"));
        if (currency is null) throw new InvalidDataException("The invoice currency is required.");
        var lines = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray() :
            root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Take(10001).ToArray();
        if (lines.Length is 0 or > 10000) throw new InvalidDataException("Invoice lines are missing or exceed the limit.");
        var lineAmounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            XElement? id, amount;
            if (cii)
            {
                var document = One(line, Ram + "AssociatedDocumentLineDocument");
                var subtype = Text(One(document, Ram + "LineStatusReasonCode"));
                if (subtype is not (null or "DETAIL") || One(document, Ram + "ParentLineID") is not null) throw new InvalidDataException("Grouped line requires group-specific evidence.");
                id = One(document, Ram + "LineID");
                amount = One(One(One(line, Ram + "SpecifiedLineTradeSettlement"), Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "LineTotalAmount");
            }
            else
            {
                if (line.Elements(Cac + "BillingReference").Any(r => r.Element(Cac + "BillingReferenceLine") is not null ||
                    r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "DocumentStatusCode") is not null))
                    throw new InvalidDataException("Grouped line requires group-specific evidence.");
                id = One(line, Cbc + "ID");
                amount = One(line, Cbc + "LineExtensionAmount");
            }
            var lineId = Text(id);
            if (lineId is null || !lineAmounts.TryAdd(lineId, Number(amount, currency))) throw new InvalidDataException("A line amount is missing or ambiguous.");
        }
        var totals = cii ? One(settlement, Ram + "SpecifiedTradeSettlementHeaderMonetarySummation") : One(root, Cac + "LegalMonetaryTotal");
        if (totals is null) throw new InvalidDataException("Invoice totals are missing.");
        var mappings = cii
            ? new[] { ("BT-106", "LineTotalAmount"), ("BT-107", "AllowanceTotalAmount"), ("BT-108", "ChargeTotalAmount"), ("BT-109", "TaxBasisTotalAmount"), ("BT-112", "GrandTotalAmount"), ("BT-113", "TotalPrepaidAmount"), ("BT-115", "DuePayableAmount") }
            : new[] { ("BT-106", "LineExtensionAmount"), ("BT-107", "AllowanceTotalAmount"), ("BT-108", "ChargeTotalAmount"), ("BT-109", "TaxExclusiveAmount"), ("BT-112", "TaxInclusiveAmount"), ("BT-113", "PrepaidAmount"), ("BT-115", "PayableAmount") };
        var footer = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (key, name) in mappings)
        {
            var field = One(totals, (cii ? Ram : Cbc) + name);
            if (field is not null) footer.Add(key, Number(field, currency));
        }
        var taxAmounts = cii ? totals.Elements(Ram + "TaxTotalAmount").ToArray() : root.Elements(Cac + "TaxTotal").Elements(Cbc + "TaxAmount").ToArray();
        if (taxAmounts.Length > 1 && taxAmounts.Any(t => t.Attribute("currencyID") is null)) throw new InvalidDataException("A tax-total currency is ambiguous.");
        var tax = taxAmounts.Where(t => (string?)t.Attribute("currencyID") == currency).ToArray();
        if (tax.Length == 0 && taxAmounts.Length == 1 && taxAmounts[0].Attribute("currencyID") is null) tax = taxAmounts;
        if (tax.Length != 1) throw new InvalidDataException("Invoice-currency tax total is missing or ambiguous.");
        footer.Add("BT-110", Number(tax[0], currency));
        if (!new[] { "BT-106", "BT-109", "BT-112" }.All(footer.ContainsKey)) throw new InvalidDataException("Required totals are missing.");
        return new(currency, lineAmounts, footer);
    }

    private static bool Opposite(decimal left, decimal right) => left != 0 && right != 0 && Math.Sign(left) != Math.Sign(right);
    private static decimal Number(XElement? field, string currency)
    {
        if (field is null || field.HasElements || ((string?)field.Attribute("currencyID") is string declared && declared != currency) ||
            !FrenchCdar15Supplement.ValidAmount(field.Value) || !decimal.TryParse(field.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("An amount is missing, invalid or uses a different currency.");
        return value;
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (fields.Length > 1) throw new InvalidDataException("Ambiguous invoice field.");
        return fields.SingleOrDefault();
    }

    private static string? Text(XElement? field)
    {
        if (field?.HasElements == true) throw new InvalidDataException("Invalid invoice field.");
        return field is null || string.IsNullOrWhiteSpace(field.Value) ? null : field.Value;
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.5", "information", "Credit amount correspondence could not be established from the supplied invoices and evidence.", Rule)]);
}
