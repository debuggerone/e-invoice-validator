// Constructs selected correction reporting documents from grouped source invoices.

using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A selected-field flow 10.1 document and its source invoice identity.</summary>
public sealed record FrenchCorrectionFlow10Document(string InvoiceId, string SourceSha256, FrenchReporting15Document Document)
{
    /// <summary>The selected-field builder does not establish full AFNOR reporting coverage.</summary>
    public bool FullCoverageEstablished => false;
}

/// <summary>Constructs one selected-field flow 10.1 per group in a grouped credit or corrective invoice.</summary>
public static class FrenchCorrectionFlow10Builder
{
    private static readonly HashSet<string> CorrectionTypes = new(StringComparer.Ordinal) { "261", "262", "381", "396", "502", "503", "384", "471", "472", "473" };

    /// <remarks>
    /// The caller authenticates the source, envelopes and any UBL group amounts. Existing source readers
    /// and the reporting builder cover selected fields; the output is not a complete flow mapping.
    /// </remarks>
    public static IReadOnlyList<FrenchCorrectionFlow10Document> Create(byte[] xml,
        IReadOnlyDictionary<string, FrenchReporting15Envelope> envelopesByInvoice,
        IReadOnlyDictionary<string, string>? ublGroupGrossAmounts = null, XmlInputLimits? inputLimits = null,
        FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(envelopesByInvoice);
        var limits = inputLimits ?? new XmlInputLimits();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        if (xml.Length > limits.MaxBytes || envelopesByInvoice.Count is 0 or > 10000) throw new InvalidDataException("Correction flow input exceeds its limits.");
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        var root = FrenchBoundedXml.Load(snapshot);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                    root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
        if (!isCii && !isUbl) throw new InvalidDataException("Expected a CII or UBL invoice.");
        var processFields = isCii
            ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray()
            : root.Elements(cbc + "ProfileID").Take(2).ToArray();
        if (processFields.Length != 1 || processFields[0].HasElements) throw new InvalidDataException("The grouped invoice process is missing or ambiguous.");
        var process = processFields[0].Value;
        var type = FrenchInvoiceContext15.ReadDocumentType(snapshot);
        if (type is null || !CorrectionTypes.Contains(type)) throw new InvalidDataException("A supported credit or correction type is required.");
        var rebate = type == "262" ? FrenchGlobalRebate15Mapping.ReadForFlow(snapshot) : null;
        if (isCii && ublGroupGrossAmounts is not null) throw new InvalidDataException("UBL group gross evidence is not applicable to CII.");
        if (isUbl && ublGroupGrossAmounts is null) throw new InvalidDataException("UBL group gross evidence is required.");
        IReadOnlyList<FrenchReportingView15> views;
        if (process is "S8" or "B8" or "M8")
            views = isCii ? FrenchBidirectional15CiiReader.ReadMultiSeller(snapshot, limits) : FrenchBidirectional15UblReader.ReadMultiSeller(snapshot, ublGroupGrossAmounts!, limits);
        else if (process is "S9" or "B9" or "M9")
        {
            var pair = isCii ? FrenchBidirectional15CiiReader.Read(snapshot, limits) : FrenchBidirectional15UblReader.Read(snapshot, ublGroupGrossAmounts!, limits);
            views = [pair.SelfBilled, pair.Inverse];
        }
        else throw new InvalidDataException("A multi-seller or bidirectional billing process is required.");
        return Build(snapshot, type, hash, views, envelopesByInvoice, limits, schema, rebate);
    }

    /// <summary>Builds selected-field flow 10.1 documents from caller-authenticated source-bound views.</summary>
    public static IReadOnlyList<FrenchCorrectionFlow10Document> CreateFromViews(byte[] source, IReadOnlyList<FrenchReportingView15> views,
        IReadOnlyDictionary<string, FrenchReporting15Envelope> envelopesByInvoice, XmlInputLimits? inputLimits = null,
        FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(envelopesByInvoice);
        var limits = inputLimits ?? new XmlInputLimits();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Source invoice exceeds the input limit.");
        var snapshot = (byte[])source.Clone();
        var type = FrenchInvoiceContext15.ReadDocumentType(snapshot);
        if (type is null || !CorrectionTypes.Contains(type)) throw new InvalidDataException("A supported credit or correction source is required.");
        var rebate = type == "262" ? FrenchGlobalRebate15Mapping.ReadForFlow(snapshot) : null;
        return Build(snapshot, type, Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant(), views, envelopesByInvoice, limits, schema, rebate);
    }

    private static IReadOnlyList<FrenchCorrectionFlow10Document> Build(byte[] source, string sourceType, string hash, IReadOnlyList<FrenchReportingView15> views,
        IReadOnlyDictionary<string, FrenchReporting15Envelope> envelopesByInvoice, XmlInputLimits limits, FrenchExchangeSchemaValidator? schema,
        FrenchGlobalRebate15Fields? rebate)
    {
        if (views.Count is 0 or > 10000 || envelopesByInvoice.Count is 0 or > 10000)
            throw new InvalidDataException("Correction flow inputs exceed their limits.");
        var viewSnapshot = views.ToArray();
        var envelopes = new Dictionary<string, FrenchReporting15Envelope>(envelopesByInvoice, StringComparer.Ordinal);
        if (viewSnapshot.Length is 0 or > 10000 || viewSnapshot.Length != envelopes.Count ||
            viewSnapshot.Any(v => v is null || string.IsNullOrWhiteSpace(v.InvoiceId) || !CorrectionTypes.Contains(v.InvoiceType) || !string.Equals(v.SourceSha256, hash, StringComparison.OrdinalIgnoreCase) || !envelopes.ContainsKey(v.InvoiceId)) ||
            viewSnapshot.Select(v => v.InvoiceId).Distinct(StringComparer.Ordinal).Count() != viewSnapshot.Length ||
            envelopes.Values.Any(e => e is null) || envelopes.Values.Select(e => e.TransmissionId).Distinct(StringComparer.Ordinal).Count() != viewSnapshot.Length)
            throw new InvalidDataException("Each group requires a distinct envelope bound to its source invoice ID.");
        var result = new List<FrenchCorrectionFlow10Document>(viewSnapshot.Length);
        foreach (var view in viewSnapshot)
        {
            FrenchCorrectionFlowType15.Verify(source, sourceType, view);
            if ((view.InvoiceType == "262") != (rebate is not null) ||
                (rebate is not null && ((view.ContractReference is not null && view.ContractReference != rebate.PreviousInvoiceId) ||
                 (view.BillingPeriodStart is not null && view.BillingPeriodStart != rebate.PreviousInvoiceDate))))
                throw new InvalidDataException("The global-rebate view conflicts with the source document.");
            // The source guideline identifies flow 2; flow 10.1 uses the reporting profile.
            var reportingView = view with { ProfileId = "urn.cpro.gouv.fr:1p0:ereporting",
                ContractReference = rebate?.PreviousInvoiceId ?? view.ContractReference,
                BillingPeriodStart = rebate?.PreviousInvoiceDate ?? view.BillingPeriodStart };
            var document = FrenchReporting15DocumentBuilder.Create(envelopes[view.InvoiceId], [reportingView], limits, schema);
            result.Add(new FrenchCorrectionFlow10Document(view.InvoiceId, hash, document));
        }
        return result.AsReadOnly();
    }
}
