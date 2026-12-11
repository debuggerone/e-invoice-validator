// Builds a same-syntax source-bound flow 1 candidate from selected AFNOR mappings.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A selected-field flow 1 candidate; it does not establish full mapping coverage.</summary>
public sealed record FrenchInvoice15Flow1Candidate(byte[] Xml, string SourceSha256)
{
    public bool FullCoverageEstablished => false;
    public bool SelectedSchemaChecked { get; init; }
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Composes selected source-derived transformations for an ordinary flow 1 invoice.</summary>
public static class FrenchInvoice15Flow1Builder
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    /// <remarks>The caller authenticates the source, VATEX descriptions and selected schema. Grouped extraction and other flow 1 mappings are not established.</remarks>
    public static FrenchInvoice15Flow1Candidate Create(byte[] source, IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        var original = FrenchBoundedXml.Load(snapshot);
        if (original.DescendantsAndSelf(Ds + "Signature").Any() || original.Descendants(Cac + "Signature").Any())
            throw new InvalidDataException("A signed invoice cannot be changed into a flow 1 candidate.");
        var cii = original.Name == Cii + "CrossIndustryInvoice";
        if (!cii && original.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            original.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            throw new InvalidDataException("Unsupported invoice syntax.");
        var process = cii
            ? original.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
            : original.Elements(Cbc + "ProfileID").Take(2).ToArray();
        if (process.Length > 1 || process.Any(x => x.HasElements) || process.Any(x => x.Value is "S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
            throw new InvalidDataException("Grouped or ambiguous invoice processes need separate flow allocation.");
        var root = FrenchInvoice15AddressMapping.Map(snapshot);
        var addressBytes = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        root = FrenchInvoice15VatExemptionMapping.MapFlow1(addressBytes, verifiedDescriptions);
        if (cii)
        {
            foreach (var note in root.Elements(Cii + "ExchangedDocument").Elements(Ram + "IncludedNote"))
            {
                var subject = note.Elements(Ram + "SubjectCode").Take(2).ToArray();
                var content = note.Elements(Ram + "Content").Take(2).ToArray();
                if (subject.Length > 1 || content.Length > 1 || subject.Any(x => x.HasElements) || content.Any(x => x.HasElements)) throw new InvalidDataException("An invoice note is ambiguous.");
                if (content.Length == 1)
                {
                    if (subject.SingleOrDefault()?.Value == "TXD" && content[0].Value == "MEMBRE_ASSUJETTI_UNIQUE") content[0].Value = "Membre d'un assujetti unique";
                    content[0].Value = FrenchReporting15Mapping.TruncateReportingText(content[0].Value);
                }
            }
            foreach (var code in root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax").Elements(Ram + "DueDateTypeCode"))
            {
                if (code.HasElements) throw new InvalidDataException("An invoice VAT due-date code is ambiguous.");
                if (code.Value == "29") code.Value = "5";
            }
        }
        else
        {
            // UBL embeds the note subject in its five-character prefix.
            foreach (var note in root.Elements(Cbc + "Note"))
            {
                if (note.HasElements) throw new InvalidDataException("An invoice note is ambiguous.");
                var text = note.Value;
                var prefix = text.Length >= 5 && text[0] == '#' && text[4] == '#' ? text[..5] : "";
                var content = text[prefix.Length..];
                if (prefix == "#TXD#" && content == "MEMBRE_ASSUJETTI_UNIQUE") content = "Membre d'un assujetti unique";
                note.Value = prefix + FrenchReporting15Mapping.TruncateReportingText(content);
            }
            foreach (var code in root.Elements(Cac + "InvoicePeriod").Elements(Cbc + "DescriptionCode"))
            {
                if (code.HasElements) throw new InvalidDataException("An invoice VAT due-date code is ambiguous.");
                if (code.Value == "35") code.Value = "3";
            }
        }
        var output = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        if (schema is not null)
        {
            var validation = schema.CheckInvoice(output, limits);
            if (!validation.Complete || !validation.SchemaConformant) throw new InvalidDataException("The selected flow 1 schema rejected the candidate.");
        }
        return new(output, Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant())
            { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256 };
    }
}
