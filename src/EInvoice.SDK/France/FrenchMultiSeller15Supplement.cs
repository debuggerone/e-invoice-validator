// Checks mapped multi-seller invoice line identities for AFNOR 1.5.

using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of the selected multi-seller checks, not complete invoice validation.</summary>
public sealed record FrenchMultiSeller15Result(bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Checks seller identity inheritance and grouped line totals for mapped CII and UBL lines.</summary>
public static class FrenchMultiSeller15Supplement
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly HashSet<string> OtherProcesses = new(StringComparer.Ordinal)
        { "B1", "S1", "M1", "B2", "S2", "M2", "S3", "B4", "S4", "M4", "S5", "S6", "B7", "S7" };
    private sealed record Line(string? Id, string? ParentId, string? SellerId, string? SellerName, string? SellerCountry, string? Subtype, XElement? NetAmount, XElement[] TaxAmounts, string? GrossAmount, string? GrossCurrency, string[] InvoiceIds, string[] SellerProcesses, string[] ExemptionReasons, bool HasPriorInvoice);
    private sealed record TaxBreakdown(string? Reason, XElement? Amount, bool ReasonUnknown, bool Uncertain);

    /// <param name="groupGrossAmounts">Optional externally supplied UBL group gross amounts, keyed by line ID. They are not authenticated by this check.</param>
    public static FrenchMultiSeller15Result Check(byte[] xml, IReadOnlyDictionary<string, string>? groupGrossAmounts = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            static XElement? One(XElement? parent, XName name)
            {
                var elements = parent?.Elements(name).Take(2).ToArray() ?? [];
                if (elements.Length > 1) throw new InvalidDataException("Ambiguous group field.");
                return elements.SingleOrDefault();
            }
            static string? Scalar(XElement? element)
            {
                if (element?.HasElements == true) throw new InvalidDataException("Invalid group field.");
                return element?.Value;
            }
            static TaxBreakdown? MapTax(XElement tax, bool isCii)
            {
                var categories = isCii ? new[] { tax } : tax.Elements(Cac + "TaxCategory").Take(2).ToArray();
                if (categories.Length != 1) return new(null, null, true, true);
                var category = categories[0];
                var reasons = category.Elements(isCii ? Ram + "ExemptionReason" : Cbc + "TaxExemptionReason").Take(2).ToArray();
                if (reasons.Length > 1 || reasons.Any(r => r.HasElements)) return new(null, null, true, true);
                if (reasons.Length == 0) return null;
                XElement[] types;
                if (isCii) types = category.Elements(Ram + "TypeCode").Take(2).ToArray();
                else
                {
                    var schemes = category.Elements(Cac + "TaxScheme").Take(2).ToArray();
                    types = schemes.Length == 1 ? schemes[0].Elements(Cbc + "ID").Take(2).ToArray() : [];
                }
                var unknownType = types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value);
                if (!unknownType && types[0].Value != "VAT") return null;
                var amounts = tax.Elements(isCii ? Ram + "CalculatedAmount" : Cbc + "TaxAmount").Take(2).ToArray();
                return new(reasons[0].Value, amounts.Length == 1 ? amounts[0] : null, false, unknownType || amounts.Length != 1);
            }
            if (groupGrossAmounts is { Count: > 10_000 }) return Incomplete();
            var suppliedGross = groupGrossAmounts is null ? null : new Dictionary<string, string>(groupGrossAmounts, StringComparer.Ordinal);
            if (suppliedGross is not null && suppliedGross.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Key.Length > 256 || p.Value is null || p.Value.Length > 36)) return Incomplete();
            var incompleteGrossEvidence = false;
            var root = FrenchBoundedXml.Load(xml);
            string? process;
            string? type;
            var typeAmbiguous = false;
            string? documentId;
            string? mainSellerId;
            string? invoiceCurrency;
            Line[] lines;
            TaxBreakdown[] taxBreakdowns;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                if (suppliedGross is { Count: > 0 }) incompleteGrossEvidence = true;
                process = Scalar(One(One(One(root, Cii + "ExchangedDocumentContext"), Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID"));
                if (process is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
                    return !incompleteGrossEvidence && process is not null && OtherProcesses.Contains(process) ? new(true, []) : Incomplete();
                _ = One(root, Cii + "SupplyChainTradeTransaction");
                _ = One(root.Element(Cii + "SupplyChainTradeTransaction"), Ram + "ApplicableHeaderTradeSettlement");
                var documents = root.Elements(Cii + "ExchangedDocument").Take(2).ToArray();
                var ciiTypes = documents.Elements(Ram + "TypeCode").Take(2).ToArray();
                typeAmbiguous = documents.Length > 1 || ciiTypes.Length > 1 || ciiTypes.Any(t => t.HasElements);
                type = typeAmbiguous ? null : ciiTypes.SingleOrDefault()?.Value;
                documentId = (string?)root.Element(Cii + "ExchangedDocument")?.Element(Ram + "ID");
                mainSellerId = (string?)root.Element(Cii + "SupplyChainTradeTransaction")?.Element(Ram + "ApplicableHeaderTradeAgreement")
                    ?.Element(Ram + "SellerTradeParty")?.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID");
                invoiceCurrency = Scalar(One(One(One(root, Cii + "SupplyChainTradeTransaction"), Ram + "ApplicableHeaderTradeSettlement"), Ram + "InvoiceCurrencyCode"));
                taxBreakdowns = (root.Element(Cii + "SupplyChainTradeTransaction")?.Element(Ram + "ApplicableHeaderTradeSettlement")?.Elements(Ram + "ApplicableTradeTax") ?? [])
                    .Select(t => MapTax(t, true)).Where(t => t is not null).Select(t => t!).ToArray();
                lines = (root.Element(Cii + "SupplyChainTradeTransaction")?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? [])
                    .Select(l => new Line(Scalar(One(One(l, Ram + "AssociatedDocumentLineDocument"), Ram + "LineID")),
                        Scalar(One(One(l, Ram + "AssociatedDocumentLineDocument"), Ram + "ParentLineID")),
                        (string?)l.Element(Ram + "SpecifiedLineTradeAgreement")?.Element(Ram + "ItemSellerTradeParty")?.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID"),
                        (string?)l.Element(Ram + "SpecifiedLineTradeAgreement")?.Element(Ram + "ItemSellerTradeParty")?.Element(Ram + "Name"),
                        (string?)l.Element(Ram + "SpecifiedLineTradeAgreement")?.Element(Ram + "ItemSellerTradeParty")?.Element(Ram + "PostalTradeAddress")?.Element(Ram + "CountryID"),
                        Scalar(One(One(l, Ram + "AssociatedDocumentLineDocument"), Ram + "LineStatusReasonCode")),
                        One(One(One(l, Ram + "SpecifiedLineTradeSettlement"), Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "LineTotalAmount"),
                        (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Element(Ram + "SpecifiedTradeSettlementLineMonetarySummation")?.Elements(Ram + "TaxTotalAmount") ?? []).ToArray(),
                        Scalar(One(One(One(l, Ram + "SpecifiedLineTradeSettlement"), Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "GrandTotalAmount")),
                        (string?)One(One(One(l, Ram + "SpecifiedLineTradeSettlement"), Ram + "SpecifiedTradeSettlementLineMonetarySummation"), Ram + "GrandTotalAmount")?.Attribute("currencyID"),
                        (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                            .Where(d => (string?)d.Element(Ram + "TypeCode") == "130" && (string?)d.Element(Ram + "ReferenceTypeCode") == "AFL").SelectMany(d => d.Elements(Ram + "IssuerAssignedID")).Select(e => e.Value).ToArray(),
                        (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "AdditionalReferencedDocument") ?? [])
                            .Where(d => (string?)d.Element(Ram + "TypeCode") == "130" && (string?)d.Element(Ram + "ReferenceTypeCode") == "AVV").SelectMany(d => d.Elements(Ram + "IssuerAssignedID")).Select(e => e.Value).ToArray(),
                        (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "ApplicableTradeTax") ?? [])
                            .SelectMany(t => t.Elements(Ram + "ExemptionReason")).Select(e => e.Value).ToArray(),
                        (l.Element(Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? [])
                            .Any(d => !string.IsNullOrWhiteSpace((string?)d.Element(Ram + "IssuerAssignedID")) &&
                                !string.IsNullOrWhiteSpace((string?)d.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString"))))).ToArray();
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                process = Scalar(One(root, Cbc + "ProfileID"));
                var ublTypes = root.Elements(Cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
                typeAmbiguous = ublTypes.Length > 1 || ublTypes.Any(t => t.HasElements);
                type = typeAmbiguous ? null : ublTypes.SingleOrDefault()?.Value;
                if (process is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
                    return process is not null && OtherProcesses.Contains(process) ? new(true, []) : Incomplete();
                taxBreakdowns = root.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cac + "TaxSubtotal"))
                    .Select(t => MapTax(t, false)).Where(t => t is not null).Select(t => t!).ToArray();
                documentId = Scalar(One(root, Cbc + "ID"));
                invoiceCurrency = Scalar(One(root, Cbc + "DocumentCurrencyCode"));
                mainSellerId = (string?)root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")
                    ?.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID");
                if (string.IsNullOrWhiteSpace(documentId)) return Incomplete();
                var mapped = new List<Line>();
                foreach (var line in root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine"))
                {
                    var parents = line.Elements(Cac + "BillingReference")
                        .Where(r => (string?)r.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID") == documentId)
                        .SelectMany(r => r.Elements(Cac + "BillingReferenceLine")).SelectMany(r => r.Elements(Cbc + "ID")).ToArray();
                    if (parents.Length > 1) return Incomplete();
                    var subtypes = line.Elements(Cac + "BillingReference")
                        .Select(r => r.Element(Cac + "InvoiceDocumentReference"))
                        .Where(r => (string?)r?.Element(Cbc + "ID") == documentId)
                        .SelectMany(r => r!.Elements(Cbc + "DocumentStatusCode")).ToArray();
                    if (subtypes.Length > 1) return Incomplete();
                    mapped.Add(new Line(Scalar(One(line, Cbc + "ID")), (string?)parents.SingleOrDefault(),
                        (string?)line.Element(Cac + "Item")?.Element(Cac + "ManufacturerParty")?.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID"),
                        (string?)line.Element(Cac + "Item")?.Element(Cac + "ManufacturerParty")?.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "RegistrationName"),
                        (string?)line.Element(Cac + "Item")?.Element(Cac + "ManufacturerParty")?.Element(Cac + "PostalAddress")?.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode"),
                        (string?)subtypes.SingleOrDefault(), One(line, Cbc + "LineExtensionAmount"),
                        line.Elements(Cac + "TaxTotal").SelectMany(t => t.Elements(Cbc + "TaxAmount")).ToArray(), null, null,
                        line.Elements(Cac + "DocumentReference").Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130").SelectMany(d => d.Elements(Cbc + "ID"))
                            .Where(id => (string?)id.Attribute("schemeID") == "AFL").Select(id => id.Value).ToArray(),
                        line.Elements(Cac + "DocumentReference").Where(d => (string?)d.Element(Cbc + "DocumentTypeCode") == "130").SelectMany(d => d.Elements(Cbc + "ID"))
                            .Where(id => (string?)id.Attribute("schemeID") == "AVV").Select(id => id.Value).ToArray(),
                        (line.Element(Cac + "Item")?.Elements(Cac + "ClassifiedTaxCategory") ?? [])
                            .SelectMany(t => t.Elements(Cbc + "TaxExemptionReason")).Select(e => e.Value).ToArray(),
                        line.Elements(Cac + "BillingReference").SelectMany(r => r.Elements(Cac + "InvoiceDocumentReference"))
                            .Any(d => !string.IsNullOrWhiteSpace((string?)d.Element(Cbc + "ID")) &&
                                ((string?)d.Element(Cbc + "ID") != documentId ||
                                 (d.Element(Cbc + "DocumentStatusCode") is null && d.Parent?.Element(Cac + "BillingReferenceLine")?.Element(Cbc + "ID") is null)) &&
                                !string.IsNullOrWhiteSpace((string?)d.Element(Cbc + "IssueDate")))));
                }
                lines = mapped.ToArray();
                if (suppliedGross is not null)
                {
                    if (suppliedGross.Values.Any(value => value is null)) return Incomplete();
                    var groupLineIds = lines.Where(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && !string.IsNullOrWhiteSpace(l.Id))
                        .Select(l => l.Id!).ToHashSet(StringComparer.Ordinal);
                    if (suppliedGross.Keys.Any(id => !groupLineIds.Contains(id))) incompleteGrossEvidence = true;
                    lines = lines.Select(l => l.Id is not null && groupLineIds.Contains(l.Id) && suppliedGross.TryGetValue(l.Id, out var gross) ? l with { GrossAmount = gross } : l).ToArray();
                }
            }
            else return Incomplete();
            if (process is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9")) return new(true, []);
            var issues = new List<Issue>();
            if (typeAmbiguous)
                issues.Add(new Issue("france-invoice-1.5", "information", "The invoice type is ambiguous for grouped correction checks."));
            var groupMissingPrior = lines.Any(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && !l.HasPriorInvoice);
            // The source descriptions disagree on the applicable frameworks.
            // This finding does not depend on the rest of the line hierarchy.
            var conflictingBd14 = groupMissingPrior && process is ("S8" or "B8" or "M8" or "S9" or "B9" or "M9") && type is ("261" or "502" or "471" or "473");
            if (conflictingBd14)
                issues.Add(new Issue("france-invoice-1.5", "information", "BD-14 has conflicting framework codes in the specification text and Annex A.", "BR-FR-BD-14"));
            FrenchMultiSeller15Result IncompleteWithFindings()
            {
                // Even if another part of the hierarchy is unusable, no group
                // can contain more DETAIL lines than there are lines in the
                // document. A difference beyond that conservative upper bound
                // violates either interpretation of the tolerance.
                var ids = lines.Where(l => !string.IsNullOrWhiteSpace(l.Id)).GroupBy(l => l.Id!, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                foreach (var group in lines.Where(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && !string.IsNullOrWhiteSpace(l.Id)))
                {
                    if (ids[group.Id!] != 1 || group.NetAmount is null || group.NetAmount.HasElements ||
                        (group.NetAmount.Attribute("currencyID") is not null && (string.IsNullOrWhiteSpace(invoiceCurrency) || (string?)group.NetAmount.Attribute("currencyID") != invoiceCurrency)) ||
                        (group.GrossCurrency is not null && (string.IsNullOrWhiteSpace(invoiceCurrency) || group.GrossCurrency != invoiceCurrency))) continue;
                    var taxAmounts = group.TaxAmounts.Where(t => t.Attribute("currencyID") is null ||
                        (!string.IsNullOrWhiteSpace(invoiceCurrency) && (string?)t.Attribute("currencyID") == invoiceCurrency)).Take(2).ToArray();
                    if (taxAmounts.Length != 1 || taxAmounts[0].HasElements || !TryCents(group.NetAmount.Value, out var net) ||
                        !TryCents(taxAmounts[0].Value, out var tax) || !TryCents(group.GrossAmount, out var gross)) continue;
                    if (BigInteger.Abs(gross - net - tax) > lines.Length && !issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error"))
                        issues.Add(new Issue("france-invoice-1.5", "error", "The grouped gross amount must match net plus tax within the detail-line tolerance.", "BR-FR-MV-10"));
                }
                return issues.Count == 0 ? Incomplete() : Incomplete(issues);
            }
            if (lines.Any(l => string.IsNullOrWhiteSpace(l.Id)) || lines.Select(l => l.Id!).Distinct(StringComparer.Ordinal).Count() != lines.Length) return IncompleteWithFindings();
            var byId = lines.ToDictionary(l => l.Id!, StringComparer.Ordinal);
            if (lines.Any(l => !string.IsNullOrWhiteSpace(l.ParentId) && !byId.ContainsKey(l.ParentId!))) return IncompleteWithFindings();
            if (lines.Any(l => l.Subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION"))) return IncompleteWithFindings();
            var parentState = new Dictionary<string, byte>(StringComparer.Ordinal);
            foreach (var start in lines)
            {
                var path = new List<string>();
                var current = start;
                while (true)
                {
                    if (parentState.TryGetValue(current.Id!, out var state))
                    {
                        if (state == 1) return IncompleteWithFindings();
                        break;
                    }
                    parentState[current.Id!] = 1;
                    path.Add(current.Id!);
                    if (string.IsNullOrWhiteSpace(current.ParentId)) break;
                    current = byId[current.ParentId!];
                }
                foreach (var id in path) parentState[id] = 2;
            }
            var invalid = lines.Any(l => string.IsNullOrWhiteSpace(l.SellerId) ||
                (!string.IsNullOrWhiteSpace(l.ParentId) && l.SellerId != byId[l.ParentId!].SellerId));
            if (root.Name != Cii + "CrossIndustryInvoice" && suppliedGross is not null && lines.Any(l => l.Subtype == "GROUP" &&
                string.IsNullOrWhiteSpace(l.ParentId) && l.GrossAmount is not null && !FrenchCdar15Supplement.ValidAmount(l.GrossAmount)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A supplied group gross amount exceeds the permitted length or decimal precision.", "BR-FR-DEC-01"));
            if (invalid) issues.Add(new Issue("france-invoice-1.5", "error", "Each line needs a seller identifier matching its parent line, when present.", "BR-FR-MV-06"));
            var incompleteGroupMetadata = lines.Any(l => l.InvoiceIds.Length > 1);
            if (lines.Any(l => l.InvoiceIds.Length == 0 || (l.InvoiceIds.Length == 1 && (string.IsNullOrWhiteSpace(l.InvoiceIds[0]) ||
                (!string.IsNullOrWhiteSpace(l.ParentId) && byId[l.ParentId!].InvoiceIds.Length <= 1 &&
                 (byId[l.ParentId!].InvoiceIds.Length == 0 || l.InvoiceIds[0] != byId[l.ParentId!].InvoiceIds[0]))))))
                issues.Add(new Issue("france-invoice-1.5", "error", "Each line needs an AFL invoice identifier matching its parent line, when present.", "BR-FR-MV-07"));
            if (lines.Any(l => l.InvoiceIds.Length == 1 && !string.IsNullOrWhiteSpace(l.InvoiceIds[0]) &&
                !l.ExemptionReasons.Any(reason => reason.StartsWith("#" + l.InvoiceIds[0] + "#", StringComparison.Ordinal))))
                issues.Add(new Issue("france-invoice-1.5", "error", "Each line needs a VAT exemption reason beginning with its invoice identifier in hash marks.", "BR-FR-MV-08"));
            var groupIds = lines.Where(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && l.InvoiceIds.Length == 1).Select(l => l.InvoiceIds[0]).ToArray();
            if (groupIds.Distinct(StringComparer.Ordinal).Count() != groupIds.Length || groupIds.Any(id => id.Length is 0 or >= 35 ||
                id.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/'))))
                issues.Add(new Issue("france-invoice-1.5", "error", "Grouped invoice identifiers must be unique, shorter than 35 characters and use the permitted characters.", "BR-FR-MV-12"));
            if (!string.IsNullOrWhiteSpace(mainSellerId) && !string.IsNullOrWhiteSpace(documentId) &&
                lines.Any(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && l.SellerId == mainSellerId) &&
                !groupIds.Contains(documentId, StringComparer.Ordinal))
                issues.Add(new Issue("france-invoice-1.5", "error", "A group must reference the main invoice number when the main seller has a line group.", "BR-FR-MV-11"));
            if (groupMissingPrior && process is ("S8" or "B8" or "M8") && type is ("384" or "472" or "381" or "396" or "503"))
                issues.Add(new Issue("france-invoice-1.5", "error", "Each grouped correction or credit requires a prior invoice identifier and date.", "BR-FR-MV-14"));
            var children = lines.Where(l => !string.IsNullOrWhiteSpace(l.ParentId)).ToLookup(l => l.ParentId!, StringComparer.Ordinal);
            var taxesByInvoice = taxBreakdowns.Where(t => t.Reason is not null && t.Reason.StartsWith('#') && t.Reason.IndexOf('#', 1) > 1)
                .ToLookup(t => t.Reason![1..t.Reason!.IndexOf('#', 1)], StringComparer.Ordinal);
            var unknownTaxReason = taxBreakdowns.Any(t => t.ReasonUnknown);
            var uncertainTaxInvoices = taxBreakdowns.Where(t => t.Uncertain && t.Reason is not null && t.Reason.StartsWith('#') && t.Reason.IndexOf('#', 1) > 1)
                .Select(t => t.Reason![1..t.Reason!.IndexOf('#', 1)]).ToHashSet(StringComparer.Ordinal);
            var taxSums = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            var invalidTaxSums = new HashSet<string>(StringComparer.Ordinal);
            var ambiguousGrossTolerance = false;
            var incompleteGrossComparison = false;
            var incompleteTaxBreakdowns = false;
            var incompleteNetSum = false;
            bool ReadNet(XElement? field, out BigInteger amount)
            {
                amount = BigInteger.Zero;
                if (field is null || field.HasElements) return false;
                var currency = (string?)field.Attribute("currencyID");
                if (currency is not null && (string.IsNullOrWhiteSpace(invoiceCurrency) || currency != invoiceCurrency)) return false;
                return TryCents(field.Value, out amount);
            }
            foreach (var group in lines.Where(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId)))
            {
                var matchingTaxAmounts = group.TaxAmounts.Where(t => t.Attribute("currencyID") is null ||
                    (!string.IsNullOrWhiteSpace(invoiceCurrency) && (string?)t.Attribute("currencyID") == invoiceCurrency)).ToArray();
                var taxAmbiguous = matchingTaxAmounts.Length > 1 || matchingTaxAmounts.Any(t => t.HasElements) || (group.TaxAmounts.Length > 0 && matchingTaxAmounts.Length == 0);
                if (taxAmbiguous) { incompleteGrossComparison = true; incompleteTaxBreakdowns = true; }
                var taxAmount = taxAmbiguous ? null : (string?)matchingTaxAmounts.SingleOrDefault();
                var grossCurrencyUnknown = group.GrossCurrency is not null && string.IsNullOrWhiteSpace(invoiceCurrency);
                var grossCurrencyMatches = !grossCurrencyUnknown && (group.GrossCurrency is null || group.GrossCurrency == invoiceCurrency);
                if (grossCurrencyUnknown) incompleteGrossComparison = true;
                else if (!grossCurrencyMatches)
                {
                    incompleteGrossComparison = true;
                    if (!issues.Any(i => i.Rule == "BR-FR-MV-03"))
                        issues.Add(new Issue("france-invoice-1.5", "error", "The grouped gross amount must use the invoice currency.", "BR-FR-MV-03"));
                }
                var processAmbiguous = group.SellerProcesses.Length > 1;
                if (processAmbiguous) incompleteGroupMetadata = true;
                if (string.IsNullOrWhiteSpace(group.SellerName) || string.IsNullOrWhiteSpace(group.SellerId) || string.IsNullOrWhiteSpace(group.SellerCountry) ||
                    group.InvoiceIds.Length == 0 || (group.InvoiceIds.Length == 1 && string.IsNullOrWhiteSpace(group.InvoiceIds[0])) ||
                    (!processAmbiguous && (group.SellerProcesses.Length == 0 || string.IsNullOrWhiteSpace(group.SellerProcesses[0]) || group.SellerProcesses[0] is "S8" or "B8" or "M8" or "S9" or "B9" or "M9")) ||
                    (root.Name == Cii + "CrossIndustryInvoice" && string.IsNullOrWhiteSpace(group.GrossAmount)))
                {
                    if (!issues.Any(i => i.Rule == "BR-FR-MV-03"))
                        issues.Add(new Issue("france-invoice-1.5", "error", "Grouped lines require seller details, invoice reference, non-group seller process and gross amount.", "BR-FR-MV-03"));
                }
                var groupNetKnown = ReadNet(group.NetAmount, out var groupAmount);
                if (!groupNetKnown) { incompleteNetSum = true; incompleteGrossComparison = true; }
                var sum = BigInteger.Zero;
                var childrenComplete = true;
                foreach (var child in children[group.Id!])
                {
                    if (!ReadNet(child.NetAmount, out var amount)) { childrenComplete = false; break; }
                    sum += amount;
                }
                if (!childrenComplete) incompleteNetSum = true;
                else if (groupNetKnown && groupAmount != sum && !issues.Any(i => i.Rule == "BR-FR-MV-05"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "The grouped line net amount must equal the sum of its direct child line net amounts.", "BR-FR-MV-05"));
                if (group.InvoiceIds.Length == 1 && !string.IsNullOrWhiteSpace(group.InvoiceIds[0]))
                {
                    var invoiceId = group.InvoiceIds[0];
                    var unknownBreakdowns = unknownTaxReason || uncertainTaxInvoices.Contains(invoiceId);
                    if (unknownBreakdowns) incompleteTaxBreakdowns = true;
                    if (taxAmount is null && !taxAmbiguous)
                    {
                        if (!issues.Any(i => i.Rule == "BR-FR-MV-09"))
                            issues.Add(new Issue("france-invoice-1.5", "error", "A grouped line requires a tax amount for comparison with its tax breakdowns.", "BR-FR-MV-09"));
                    }
                    else if (taxAmount is not null && !unknownBreakdowns)
                    {
                        var validTaxSum = !invalidTaxSums.Contains(invoiceId);
                        if (validTaxSum && !taxSums.TryGetValue(invoiceId, out _))
                        {
                            var calculatedTax = BigInteger.Zero;
                            foreach (var taxBreakdown in taxesByInvoice[invoiceId])
                            {
                                if (root.Name != Cii + "CrossIndustryInvoice" && taxBreakdown.Amount?.Attribute("currencyID") is null)
                                { validTaxSum = false; break; }
                                if (!ReadNet(taxBreakdown.Amount, out var taxPart)) { validTaxSum = false; break; }
                                calculatedTax += taxPart;
                            }
                            if (validTaxSum) taxSums.Add(invoiceId, calculatedTax);
                            else { incompleteTaxBreakdowns = true; invalidTaxSums.Add(invoiceId); }
                        }
                        if (validTaxSum)
                        {
                            if (!TryCents(taxAmount, out var groupTax)) incompleteTaxBreakdowns = true;
                            else if (groupTax != taxSums[invoiceId] && !issues.Any(i => i.Rule == "BR-FR-MV-09"))
                                issues.Add(new Issue("france-invoice-1.5", "error", "The grouped line tax must equal the sum of matching invoice tax breakdowns.", "BR-FR-MV-09"));
                        }
                    }
                }
                if (group.GrossAmount is not null && grossCurrencyMatches && groupNetKnown)
                {
                    if (!TryCents(group.GrossAmount, out var gross) || !TryCents(taxAmount, out var tax))
                    { incompleteGrossComparison = true; continue; }
                    var directDetails = children[group.Id!].Count(l => l.Subtype == "DETAIL");
                    var descendantDetails = 0;
                    var pending = new Stack<string>();
                    var visited = new HashSet<string>(StringComparer.Ordinal) { group.Id! };
                    pending.Push(group.Id!);
                    while (pending.Count > 0)
                    {
                        foreach (var child in children[pending.Pop()])
                        {
                            if (!visited.Add(child.Id!)) return Incomplete(issues);
                            if (child.Subtype == "DETAIL") descendantDetails++;
                            pending.Push(child.Id!);
                        }
                    }
                    var difference = BigInteger.Abs(gross - groupAmount - tax);
                    if (difference > descendantDetails)
                    {
                        if (!issues.Any(i => i.Rule == "BR-FR-MV-10"))
                            issues.Add(new Issue("france-invoice-1.5", "error", "The grouped gross amount must match net plus tax within the detail-line tolerance.", "BR-FR-MV-10"));
                    }
                    else if (difference > directDetails) ambiguousGrossTolerance = true;
                }
            }
            // AFNOR does not assign the group gross amount to a UBL 2.1 field.
            // A caller may provide it explicitly, without asserting its provenance here.
            if (ambiguousGrossTolerance)
                issues.Add(new Issue("france-invoice-1.5", "information", "The grouped gross tolerance depends on how nested detail lines are counted.", "BR-FR-MV-10"));
            if (incompleteTaxBreakdowns)
                issues.Add(new Issue("france-invoice-1.5", "information", "The VAT breakdowns for a grouped invoice could not be identified unambiguously.", "BR-FR-MV-09"));
            if (incompleteNetSum)
                issues.Add(new Issue("france-invoice-1.5", "information", "The grouped net total could not be compared with all direct child amounts.", "BR-FR-MV-05"));
            if (incompleteGrossComparison)
                issues.Add(new Issue("france-invoice-1.5", "information", "The grouped gross comparison requires unambiguous amounts in the invoice currency.", "BR-FR-MV-10"));
            if (incompleteGroupMetadata)
                issues.Add(new Issue("france-invoice-1.5", "information", "Some grouped invoice or seller process references are ambiguous."));
            if (incompleteGrossEvidence)
                issues.Add(new Issue("france-invoice-1.5", "information", "Some supplied UBL group gross amounts could not be applied.", "BR-FR-MV-10"));
            var complete = !typeAmbiguous && !incompleteGrossEvidence && !incompleteGroupMetadata && !incompleteNetSum && !incompleteGrossComparison && !incompleteTaxBreakdowns && !ambiguousGrossTolerance && !conflictingBd14 && (root.Name == Cii + "CrossIndustryInvoice" || !lines.Any(l => l.Subtype == "GROUP" && string.IsNullOrWhiteSpace(l.ParentId) && string.IsNullOrWhiteSpace(l.GrossAmount)));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static bool TryCents(string? value, out BigInteger cents)
    {
        cents = BigInteger.Zero;
        if (string.IsNullOrEmpty(value) || value.Length > 36) return false;
        var sign = value[0] is '-' or '+' ? value[0] : '+';
        var digits = value[0] is '-' or '+' ? value[1..] : value;
        var parts = digits.Split('.');
        if (parts.Length > 2 || parts[0].Length == 0 || parts.Any(p => p.Any(c => c is < '0' or > '9')) ||
            (parts.Length == 2 && (parts[1].Length == 0 || parts[1].Length > 2))) return false;
        var fraction = parts.Length == 2 ? parts[1].PadRight(2, '0') : "00";
        if (!BigInteger.TryParse(parts[0] + fraction, NumberStyles.None, CultureInfo.InvariantCulture, out cents)) return false;
        if (sign == '-') cents = -cents;
        return true;
    }

    private static FrenchMultiSeller15Result Incomplete(IReadOnlyList<Issue> prior) =>
        new(false, prior.Concat([new Issue("france-invoice-1.5", "information", "Some multi-seller checks could not be completed.")]).ToArray());

    private static FrenchMultiSeller15Result Incomplete() => new(false, [new Issue("france-invoice-1.5", "error", "The multi-seller checks could not be completed.")]);
}
