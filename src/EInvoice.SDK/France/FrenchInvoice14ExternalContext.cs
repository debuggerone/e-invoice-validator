using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated facts about goods delivery, bound by the enclosing invoice evidence.</summary>
public sealed record FrenchInvoice14DeliveryEvidence
{
    public bool? IsGoodsSupply { get; init; }
    public bool? HeaderAddressDiffers { get; init; }
    public bool? DeliveryDateKnownAndDifferent { get; init; }
    public IReadOnlyList<FrenchDeliveryAddress15Evidence>? Addresses { get; init; }
    public FrenchDeliveryDates15Evidence? Dates { get; init; }
    /// <summary>Independently authenticated period boundaries for individual invoice lines.</summary>
    public IReadOnlyList<FrenchInvoice14LinePeriodEvidence>? LinePeriods { get; init; }
    /// <summary>Authenticated line assignments for deliveries given at header level.</summary>
    public IReadOnlyList<FrenchInvoice14HeaderDeliveryAssignment>? HeaderDeliveryAssignments { get; init; }
}

/// <summary>An authenticated UBL note section starting at a UTF-16 character offset.</summary>
public sealed record FrenchInvoice14UblNoteSection(int NoteIndex, int Offset, FrenchNoteMeaning Meaning);

/// <summary>Complete caller-authenticated boundaries and meanings for UBL invoice notes.</summary>
public sealed record FrenchInvoice14UblNoteEvidence(string InputSha256, IReadOnlyList<FrenchInvoice14UblNoteSection> Sections);

/// <summary>Caller-authenticated invoice processing and party directory facts for the 1.4 routing rules.</summary>
public sealed record FrenchInvoice14PartyEvidence(bool? ProcessedAsB2B, bool? ExpectsLifecycleStatuses)
{
    public FrenchInvoice15DirectoryEvidence? SellerDirectory { get; init; }
    public FrenchInvoice15DirectoryEvidence? BuyerDirectory { get; init; }
    /// <summary>Authenticated classification of an unmarked seller legal identifier as SIREN.</summary>
    public string? SellerSiren { get; init; }
    /// <summary>Authenticated classification of an unmarked buyer legal identifier as SIREN.</summary>
    public string? BuyerSiren { get; init; }
}

/// <summary>Explicitly requested supplemental Chorus Pro checks and caller-authenticated directory facts.</summary>
public sealed record FrenchInvoice14ChorusEvidence(bool? BuyerEndpointListed, string? BuyerSiren, FrenchChorusDirectoryEvidence? Directory);

/// <summary>Caller-authenticated external facts bound to the exact invoice bytes.</summary>
public sealed record FrenchInvoice14ExternalEvidence(string InputSha256)
{
    public FrenchInvoice14PartyEvidence? Parties { get; init; }
    public DateOnly? ValidationDate { get; init; }
    public FrenchInvoice15DuplicateEvidence? DuplicateEvidence { get; init; }
    public FrenchDepositPayment15Evidence? AdvancePayment { get; init; }
    public FrenchInvoice14DeliveryEvidence? Delivery { get; init; }
    public FrenchNoteMeaning15Evidence? NoteMeanings { get; init; }
    public FrenchInvoice14UblNoteEvidence? UblNoteSections { get; init; }
    public FrenchInvoice14EntityDirectoryEvidence? EntityDirectory { get; init; }
    public FrenchInvoice14FranchiseEvidence? Franchise { get; init; }
    /// <summary>When provided, request separate Chorus Pro checks for this exact invoice.</summary>
    public FrenchInvoice14ChorusEvidence? ChorusPro { get; init; }
}

/// <summary>Selected independent 1.4 context rule results; full conformance is not claimed.</summary>
public sealed record FrenchInvoice14ExternalResult(bool Complete, IReadOnlyDictionary<string, FrenchInvoice15BusinessResult> Rules);

/// <summary>Checks selected published 1.4 rules against explicitly authenticated, input-bound facts.</summary>
public static class FrenchInvoice14ExternalContext
{
    public static FrenchInvoice14ExternalResult Check(byte[] xml, FrenchInvoice14ExternalEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var rules = new Dictionary<string, FrenchInvoice15BusinessResult>(StringComparer.Ordinal);
        FrenchInvoice15BusinessResult Missing(string id) => new(false, [new Issue("france-invoice-1.4", "information", "Authenticated evidence is missing, mismatched or ambiguous.", id)]);
        string[] contextRules = ["BR-FR-07", "BR-FR-14", "BR-FR-CO-01", "BR-FR-CO-02", "BR-FR-CO-06", "BR-FR-CO-13", "BR-FR-CO-16", "BR-FR-CO-17"];
        if (evidence?.Parties is not null)
            contextRules = [.. contextRules, "BR-FR-10", "BR-FR-11", "BR-FR-12", "BR-FR-13", "BR-FR-21", "BR-FR-22"];
        if (evidence is null || !string.Equals(evidence.InputSha256, System.Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase))
        {
            foreach (var id in contextRules) rules[id] = Missing(id);
            return new(false, rules);
        }
        try
        {
            if (evidence.Parties is { } parties)
            {
                foreach (var seller in new[] { true, false })
                {
                    var rule = seller ? "BR-FR-10" : "BR-FR-11";
                    var directory = seller ? parties.SellerDirectory : parties.BuyerDirectory;
                    var check = directory is null
                        ? FrenchInvoice15DirectorySupplement.Check(xml, null, null, parties.ProcessedAsB2B, seller, !seller)
                        : FrenchInvoice15DirectorySupplement.CheckWithEvidence(xml, directory, seller, parties.ProcessedAsB2B);
                    rules[rule] = Convert(check.Complete, check.Issues, rule);
                }
                var lifecycle = FrenchInvoice15RoutingSupplement.CheckLifecycleAddresses(xml, parties.ExpectsLifecycleStatuses);
                foreach (var rule in new[] { "BR-FR-12", "BR-FR-13" })
                    rules[rule] = Convert(lifecycle.Complete, lifecycle.Issues, rule);
                var routing = FrenchInvoice15RoutingSupplement.CheckWithSirenClassification(xml, parties.ProcessedAsB2B, parties.SellerSiren, parties.BuyerSiren);
                foreach (var rule in new[] { "BR-FR-21", "BR-FR-22" })
                    rules[rule] = Convert(routing.Complete, routing.Issues, rule);
            }
            var issueDate = FrenchInvoiceContext15.ReadIssueDate(xml);
            rules["BR-FR-CO-01"] = issueDate is null || evidence.ValidationDate is null ? Missing("BR-FR-CO-01") :
                issueDate > evidence.ValidationDate ? new(true, [new Issue("france-invoice-1.4", "error", "The invoice date is after the authenticated control date.", "BR-FR-CO-01")]) : new(true, []);
            var duplicateContext = new FrenchInvoiceContext15Evidence(null, null, null) { DuplicateEvidence = evidence.DuplicateEvidence };
            var duplicate = FrenchInvoiceContext15.BindDuplicate(xml, duplicateContext);
            rules["BR-FR-CO-02"] = duplicate is null ? Missing("BR-FR-CO-02") : duplicate.Value ?
                new(true, [new Issue("france-invoice-1.4", "error", "The authenticated lookup identifies this invoice as a duplicate.", "BR-FR-CO-02")]) : new(true, []);
            var advance = evidence.AdvancePayment is null ? FrenchInvoice15DepositPaymentSupplement.Check(xml, null, null) : FrenchInvoice15DepositPaymentSupplement.CheckWithEvidence(xml, evidence.AdvancePayment);
            rules["BR-FR-CO-06"] = Convert(advance.Complete, advance.Issues, "BR-FR-CO-06");
            var facts = evidence.Delivery;
            var deliveryContext = facts is null && evidence.ValidationDate is null ? null : new FrenchBusinessContext15Evidence(
                evidence.ValidationDate ?? DateOnly.MinValue, null, facts?.IsGoodsSupply, facts?.HeaderAddressDiffers,
                null, null, null, null, null, false, facts?.DeliveryDateKnownAndDifferent, false, [])
            { DeliveryAddresses = facts?.Addresses, DeliveryDates = facts?.Dates };
            var address = deliveryContext is not null && (evidence.ValidationDate is not null || facts?.IsGoodsSupply == false)
                ? FrenchDeliveryAddress15.Check(xml, deliveryContext) : null;
            rules["BR-FR-14"] = address is null ? Missing("BR-FR-14") : Convert(address.Complete, address.Issues, "BR-FR-14");
            var delivery = facts?.Dates?.IsPeriodicInvoice == true
                ? FrenchInvoice14PeriodicDelivery.Check(xml, deliveryContext!, facts)
                : FrenchDeliveryDate15.Check(xml, deliveryContext);
            // The 1.4 annex also permits a line billing period. The reused direct-date
            // check does not assess that mapping, so do not reject while one is present.
            if (facts?.Dates?.IsPeriodicInvoice != true && delivery is not null && delivery.Issues.Any(i => i.Rule == "BR-FR-CO-17" && i.Severity == "error") && HasLinePeriod(xml)) delivery = null;
            rules["BR-FR-CO-17"] = delivery is null ? Missing("BR-FR-CO-17") : Convert(delivery.Complete, delivery.Issues, "BR-FR-CO-17");
            var notes = evidence.UblNoteSections is not null ? CheckUblNoteSections(xml, evidence.UblNoteSections) :
                evidence.NoteMeanings is null || HasConcatenatedUblNotes(xml) ? null : FrenchNoteMeaning15.CheckInvoiceXmlWithEvidence(xml, evidence.NoteMeanings);
            rules["BR-FR-07"] = notes is null ? Missing("BR-FR-07") : Convert(notes.Complete, notes.Issues, "BR-FR-07");
            rules["BR-FR-CO-13"] = FrenchInvoice14EntityDirectory.Check(xml, evidence.EntityDirectory);
            rules["BR-FR-CO-16"] = FrenchInvoice14FranchiseSupplement.Check(xml, evidence.Franchise);
            return new(rules.Values.All(r => r.Complete), rules);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or ArgumentException)
        {
            foreach (var id in contextRules)
                if (!rules.ContainsKey(id)) rules[id] = Missing(id);
            return new(false, rules);
        }
    }

    private static FrenchInvoice15BusinessResult Convert(bool complete, IReadOnlyList<Issue> issues, string rule)
    {
        var selected = issues.Where(i => i.Rule == rule || i.Severity == "information").Select(i => i with { Stage = "france-invoice-1.4" }).ToList();
        if (!complete && selected.Count == 0) selected.Add(new Issue("france-invoice-1.4", "information", "The contextual rule could not be assessed unambiguously.", rule));
        return new(complete, selected.AsReadOnly());
    }

    // A single line period can be projected to the shared period checker only when
    // every authenticated delivery belongs to that same line. Never generalize it
    // to other lines or accept evidence bound to a different source document.
    internal static FrenchBusinessContext15Result? CheckSingleLinePeriodicDelivery(byte[] xml, FrenchBusinessContext15Evidence context, FrenchDeliveryDates15Evidence evidence)
    {
        if (!string.Equals(evidence.InputSha256, System.Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase) ||
            !evidence.AllDeliveriesProvided || evidence.Deliveries is null || evidence.Deliveries.Count == 0 || evidence.Deliveries.Count > 10000)
            return null;
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        XElement[] lines;
        XElement[] periods;
        XElement? destination;
        if (isCii)
        {
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return null;
            lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(2).ToArray();
            var settlements = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
            if (settlements.Length != 1 || settlements[0].Elements(ram + "BillingSpecifiedPeriod").Any()) return null;
            destination = settlements[0];
            periods = lines.SelectMany(l => l.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "BillingSpecifiedPeriod")).Take(2).ToArray();
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            if (root.Elements(cac + "InvoicePeriod").Any()) return null;
            lines = root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine").Take(2).ToArray();
            destination = root;
            periods = lines.SelectMany(l => l.Elements(cac + "InvoicePeriod")).Take(2).ToArray();
        }
        else return null;
        if (lines.Length != 1 || periods.Length != 1) return null;
        var ids = (isCii ? lines[0].Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID") : lines[0].Elements(cbc + "ID")).Take(2).ToArray();
        if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) ||
            evidence.Deliveries.Any(d => d is null || d.LineId != ids[0].Value)) return null;
        destination.Add(new XElement(periods[0]));
        var projected = System.Text.Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
        var projectedEvidence = evidence with { InputSha256 = System.Convert.ToHexString(SHA256.HashData(projected)) };
        return FrenchDeliveryDate15.Check(projected, context with { DeliveryDates = projectedEvidence });
    }

    private static bool HasLinePeriod(byte[] xml)
    {
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        return root.Name == cii + "CrossIndustryInvoice"
            ? root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "BillingSpecifiedPeriod").Any()
            : root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine").Elements(cac + "InvoicePeriod").Any();
    }

    private static FrenchNoteMeaning15Result? CheckUblNoteSections(byte[] xml, FrenchInvoice14UblNoteEvidence evidence)
    {
        if (!string.Equals(evidence.InputSha256, System.Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase) ||
            evidence.Sections is null || evidence.Sections.Count > 10000) return null;
        var root = FrenchBoundedXml.Load(xml);
        if (root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return null;
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var notes = root.Elements(cbc + "Note").Take(10001).ToArray();
        if (notes.Length > 10000 || notes.Any(n => n.HasElements) ||
            evidence.Sections.Any(s => s is null || s.NoteIndex < 0 || s.NoteIndex >= notes.Length || !Enum.IsDefined(s.Meaning))) return null;
        var classified = new List<FrenchClassifiedNote15>();
        var sectionsByNote = evidence.Sections.GroupBy(s => s.NoteIndex).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Offset).ToArray());
        for (var index = 0; index < notes.Length; index++)
        {
            if (!sectionsByNote.TryGetValue(index, out var sections) || sections[0].Offset != 0) return null;
            var value = notes[index].Value;
            for (var section = 0; section < sections.Length; section++)
            {
                var offset = sections[section].Offset;
                if (offset < 0 || offset >= value.Length || (section > 0 && offset <= sections[section - 1].Offset + 4)) return null;
                var hasCode = offset + 5 <= value.Length && value[offset] == '#' && value[offset + 4] == '#';
                // Boundaries are supplied by the caller: marker-looking text within a
                // section is not silently treated as a separate business meaning.
                if (sections.Length > 1 && !hasCode) return null;
                classified.Add(new FrenchClassifiedNote15(hasCode ? value.Substring(offset + 1, 3) : null, sections[section].Meaning));
            }
        }
        return FrenchNoteMeaning15.Check(classified);
    }

    private static bool HasConcatenatedUblNotes(byte[] xml)
    {
        var root = FrenchBoundedXml.Load(xml);
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        if (root.Name.LocalName is not ("Invoice" or "CreditNote")) return false;
        return root.Elements(cbc + "Note").Any(note =>
        {
            var text = note.Value;
            var count = 0;
            for (var i = 0; i + 4 < text.Length; i++)
                if (text[i] == '#' && text[i + 4] == '#' && text.AsSpan(i + 1, 3).ToArray().All(c => c is >= 'A' and <= 'Z') && ++count > 1) return true;
            return false;
        });
    }
}
