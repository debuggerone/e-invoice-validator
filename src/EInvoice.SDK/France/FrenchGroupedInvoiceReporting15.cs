// Builds selected reporting documents from grouped French invoices and authenticated allocation context.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated header allocation for one derived invoice.</summary>
public sealed record FrenchGroupedInvoiceAllocation15(bool HeaderAllocationComplete,
    IReadOnlyList<FrenchReportingAdjustment15> DocumentAdjustments, FrenchReportingTaxRepresentative15? SellerTaxRepresentative = null);

/// <summary>Caller-authenticated reporting identifier schemes for one group.</summary>
public sealed record FrenchGroupedReportingPartySchemes15(string? SellerIdScheme = null, string? BuyerIdScheme = null);

/// <summary>Reporting envelopes and source-bound facts for the exact grouped invoice bytes.</summary>
public sealed record FrenchGroupedInvoiceReporting15Context(string SourceSha256,
    IReadOnlyDictionary<string, FrenchReporting15Envelope> EnvelopesByInvoice,
    IReadOnlyDictionary<string, string>? UblGroupGrossAmounts = null,
    IReadOnlyDictionary<string, FrenchGroupedInvoiceAllocation15>? AllocationsByInvoice = null,
    IReadOnlyDictionary<string, string>? VatExemptionDescriptions = null)
{
    /// <summary>Optional source-bound reporting schemes keyed by group invoice identifier.</summary>
    public IReadOnlyDictionary<string, FrenchGroupedReportingPartySchemes15>? PartySchemesByInvoice { get; init; }
    /// <summary>Authenticated VAT-on-debits facts keyed by group and bound to the captured source.</summary>
    public IReadOnlyDictionary<string, FrenchInvoice15Flow1VatContext>? VatOnDebitsByInvoice { get; init; }
    /// <summary>Caller-supplied assessment dates for source and target schema applicability.</summary>
    public DateOnly? SourceSchemaAssessmentDate { get; init; }
    public DateOnly? TargetSchemaAssessmentDate { get; init; }
}

/// <summary>Selected-field flow 10.1 document for one source invoice group.</summary>
public sealed record FrenchGroupedInvoiceFlow10Document(string InvoiceId, string SourceSha256, FrenchReporting15Document Document);

/// <summary>One selected-field output per invoice group, or an incomplete outcome without output.</summary>
public sealed record FrenchGroupedInvoiceReporting15Result(bool Complete, IReadOnlyList<FrenchGroupedInvoiceFlow10Document> Documents, IReadOnlyList<Issue> Issues)
{
    public bool SourceSchemaChecked { get; init; }
    public string? SourceSchemaDescriptorSha256 { get; init; }
    public bool FullCoverageEstablished => false;
}

/// <summary>Converts selected multi-seller or bidirectional source fields into flow 10.1 documents.</summary>
public static class FrenchGroupedInvoiceReporting15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchGroupedInvoiceReporting15Result Create(byte[] xml, FrenchGroupedInvoiceReporting15Context? context,
        FrenchExchangeSchemaValidator? sourceSchema = null, FrenchExchangeSchemaValidator? targetSchema = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context is null) return Incomplete("Source-bound group reporting context is required.");
        if (xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("The invoice exceeds the input limit.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (!string.Equals(context.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) return Incomplete("The reporting context does not identify the exact source invoice.");
            if (sourceSchema is not null)
            {
                var check = sourceSchema.CheckInvoice(snapshot, new XmlInputLimits(), context.SourceSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = check.Complete, SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256 };
            }
            var root = FrenchBoundedXml.Load(snapshot);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !ubl) return Incomplete("A UBL or CII invoice is required.");
            var processFields = cii ? root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
                : root.Elements(Cbc + "ProfileID").Take(2).ToArray();
            if (processFields.Length != 1 || processFields[0].HasElements) return Incomplete("The grouped invoice process is missing or ambiguous.");
            var process = processFields[0].Value;
            if (cii && context.UblGroupGrossAmounts is not null)
                return Incomplete("UBL group gross evidence cannot be used with a CII source invoice.");
            var multi = process is "S8" or "B8" or "M8";
            if (!multi && process is not ("S9" or "B9" or "M9"))
                return Incomplete("A multi-seller or bidirectional invoice process is required.");
            IReadOnlyList<FrenchReportingView15> views = cii
                ? multi ? FrenchBidirectional15CiiReader.ReadMultiSeller(snapshot) : ReadBidirectionalCii(snapshot)
                : FrenchBidirectional15UblReader.ReadForUnit(snapshot, context.UblGroupGrossAmounts, multi, new XmlInputLimits());
            // Explicit allocation may place source header adjustments on another group;
            // without a gross amount for every group, that allocation is not derivable.
            if (ubl && (context.UblGroupGrossAmounts?.Count ?? 0) < views.Count &&
                root.Elements(XName.Get("AllowanceCharge", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2")).Any())
                return Incomplete("Header adjustments require explicit UBL group gross amounts for reporting.");
            return Build(hash, views, context, sourceSchema, targetSchema);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The grouped invoice could not be mapped: " + ex.Message);
        }
    }

    private static IReadOnlyList<FrenchReportingView15> ReadBidirectionalCii(byte[] source)
    {
        var pair = FrenchBidirectional15CiiReader.Read(source);
        return [pair.SelfBilled, pair.Inverse];
    }

    /// <summary>Builds from caller-authenticated, source-bound group views; the caller must authenticate their content.</summary>
    public static FrenchGroupedInvoiceReporting15Result CreateFromViews(byte[] xml, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedInvoiceReporting15Context? context, FrenchExchangeSchemaValidator? sourceSchema = null, FrenchExchangeSchemaValidator? targetSchema = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(views);
        if (context is null || xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("Source-bound group reporting context is required within input limits.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
            if (!string.Equals(context.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) return Incomplete("The reporting context does not identify the exact source invoice.");
            var root = FrenchBoundedXml.Load(snapshot);
            var cii = root.Name == Cii + "CrossIndustryInvoice";
            var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!cii && !ubl) return Incomplete("A UBL or CII invoice is required.");
            var processFields = cii
                ? root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
                : root.Elements(Cbc + "ProfileID").Take(2).ToArray();
            if (processFields.Length != 1 || processFields[0].HasElements || processFields[0].Value is not ("S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
                return Incomplete("The source does not identify a unique grouped invoice process.");
            if (sourceSchema is not null)
            {
                var check = sourceSchema.CheckInvoice(snapshot, new XmlInputLimits(), context.SourceSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = check.Complete, SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256 };
            }
            return Build(hash, views, context, sourceSchema, targetSchema);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The grouped invoice could not be mapped: " + ex.Message);
        }
    }

    private static FrenchGroupedInvoiceReporting15Result Build(string hash, IReadOnlyList<FrenchReportingView15> views,
        FrenchGroupedInvoiceReporting15Context context, FrenchExchangeSchemaValidator? sourceSchema, FrenchExchangeSchemaValidator? targetSchema)
    {
        if (views.Count is 0 or > 10000 || context.EnvelopesByInvoice is null || context.EnvelopesByInvoice.Count != views.Count ||
            views.Any(v => v is null || string.IsNullOrWhiteSpace(v.InvoiceId) || !string.Equals(v.SourceSha256, hash, StringComparison.OrdinalIgnoreCase)) ||
            views.Select(v => v.InvoiceId).Distinct(StringComparer.Ordinal).Count() != views.Count)
            return Incomplete("Every invoice group must be uniquely bound to the exact source and its own envelope.");
        if (context.AllocationsByInvoice is not null && context.AllocationsByInvoice.Keys.Any(key => !views.Any(v => v.InvoiceId == key)))
            return Incomplete("An allocation refers to an unknown invoice group.");
        if (context.PartySchemesByInvoice is not null && (context.PartySchemesByInvoice.Count > 10000 ||
            context.PartySchemesByInvoice.Any(item => item.Value is null || !views.Any(v => v.InvoiceId == item.Key))))
            return Incomplete("A party scheme refers to an unknown invoice group.");
        if (context.VatOnDebitsByInvoice is not null && (context.VatOnDebitsByInvoice.Count > 10000 ||
            context.VatOnDebitsByInvoice.Any(item => item.Value is null || !views.Any(v => v.InvoiceId == item.Key))))
            return Incomplete("A VAT-on-debits context refers to an unknown invoice group.");
        var documents = new List<FrenchGroupedInvoiceFlow10Document>();
        var transmissionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var view in views)
        {
            if (!context.EnvelopesByInvoice.TryGetValue(view.InvoiceId, out var envelope) || envelope is null || !transmissionIds.Add(envelope.TransmissionId))
                return Incomplete("Each invoice group requires a distinct reporting envelope.");
            FrenchGroupedInvoiceAllocation15? allocation = null;
            context.AllocationsByInvoice?.TryGetValue(view.InvoiceId, out allocation);
            if (view.HasUnallocatedSourceHeaderData && (allocation is null || !allocation.HeaderAllocationComplete))
                return Incomplete("Header adjustments or tax representative data need authenticated allocation for every group.");
            if (allocation is not null && (!allocation.HeaderAllocationComplete || allocation.DocumentAdjustments is null))
                return Incomplete("Group header allocation is incomplete.");
            if (!view.HasUnallocatedSourceHeaderData && allocation is not null &&
                (allocation.DocumentAdjustments.Count != 0 || allocation.SellerTaxRepresentative is not null))
                return Incomplete("An allocation was supplied without corresponding unallocated source header data.");
            FrenchGroupedReportingPartySchemes15? schemes = null;
            context.PartySchemesByInvoice?.TryGetValue(view.InvoiceId, out schemes);
            FrenchInvoice15Flow1VatContext? vatFacts = null;
            context.VatOnDebitsByInvoice?.TryGetValue(view.InvoiceId, out vatFacts);
            var selected = view with
            {
                VatDueDateCode = ReportingVatDueCode(view, vatFacts, hash),
                Seller = SelectReportingParty(view.Seller, schemes?.SellerIdScheme),
                Buyer = SelectReportingParty(view.Buyer, schemes?.BuyerIdScheme),
                ProfileId = "urn.cpro.gouv.fr:1p0:ereporting", HasUnallocatedSourceHeaderData = false,
                DocumentAdjustments = allocation?.DocumentAdjustments ?? view.DocumentAdjustments,
                SellerTaxRepresentative = allocation?.SellerTaxRepresentative ?? view.SellerTaxRepresentative,
                VatExemptionDescriptions = context.VatExemptionDescriptions
            };
            var document = FrenchReporting15DocumentBuilder.Create(envelope, [selected]);
            if (targetSchema is not null)
            {
                var check = targetSchema.CheckReporting(document.Xml, new XmlInputLimits(), context.TargetSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, [], check.Issues) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
                document = document with { SelectedSchemaChecked = true, SchemaDescriptorSha256 = targetSchema.DescriptorSha256 };
            }
            documents.Add(new(view.InvoiceId, hash, document));
        }
        return new(true, documents.AsReadOnly(), [new Issue("france-invoice-reporting-1.5", "information", "Selected grouped source fields were mapped; full source and reporting coverage is not established.")])
        { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
    }

    private static string? ReportingVatDueCode(FrenchReportingView15 view, FrenchInvoice15Flow1VatContext? facts, string sourceHash)
    {
        if (facts is null) return view.VatDueDateCode;
        if (!string.Equals(facts.InputSha256, sourceHash, StringComparison.OrdinalIgnoreCase) ||
            (facts.IsServiceSupply != false && facts.SellerOptedVatOnDebits != false &&
             (facts.IsServiceSupply is null || facts.SellerOptedVatOnDebits is null)))
            throw new InvalidDataException("The VAT-on-debits context is missing or not bound to the source invoice.");
        if (facts.IsServiceSupply != true || facts.SellerOptedVatOnDebits != true) return view.VatDueDateCode;
        var (allowed, debitCode) = view.SourceSyntax switch
        {
            "CII" => (view.VatDueDateCode is null or "5" or "29", "5"),
            "UBL" => (view.VatDueDateCode is null or "3" or "35", "3"),
            _ => throw new InvalidDataException("The source syntax is required for VAT-on-debits mapping.")
        };
        if (!allowed) throw new InvalidDataException("The group VAT due-date code conflicts with the authenticated VAT-on-debits context.");
        return debitCode;
    }

    private static FrenchReportingParty15 SelectReportingParty(FrenchReportingParty15 party, string? suppliedScheme)
    {
        if (party.IdScheme is not null && suppliedScheme is ("0002" or "0228" or "0229") && party.IdScheme != suppliedScheme)
            throw new InvalidDataException("A supplied party scheme conflicts with the source legal identifier.");
        var scheme = suppliedScheme ?? party.IdScheme;
        var id = FrenchReporting15Mapping.MapReportingPartyIdentifier(scheme, party.Id, party.VatId, party.Country, party.PostCode, party.Name);
        return party with { Id = id, IdScheme = scheme };
    }

    private static FrenchGroupedInvoiceReporting15Result Incomplete(string message) =>
        new(false, [], [new Issue("france-invoice-reporting-1.5", "information", message)]);
}
