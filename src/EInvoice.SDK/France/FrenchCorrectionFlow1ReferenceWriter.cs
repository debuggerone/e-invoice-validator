// Applies correction type and preceding-reference fields to a caller-prepared flow 1 template.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A projected flow 1 template. Other flow mapping and validation remain the caller's responsibility.</summary>
public sealed record FrenchCorrectionFlow1Document(byte[] Xml, string SourceSha256, string TemplateSha256)
{
    public string OutputSha256 { get; } = Convert.ToHexString(SHA256.HashData(Xml)).ToLowerInvariant();
    public bool FullCoverageEstablished => false;
    public bool SelectedSchemaChecked { get; init; }
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Applies only correction type and preceding-reference mappings to a prepared flow 1 template.</summary>
public static class FrenchCorrectionFlow1ReferenceWriter
{
    private static readonly HashSet<string> CorrectionTypes = new(StringComparer.Ordinal) { "261", "262", "381", "396", "502", "503", "384", "471", "472", "473" };
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <remarks>The caller authenticates the view and prepares the other mapped fields in the target template.</remarks>
    public static FrenchCorrectionFlow1Document Apply(byte[] source, FrenchReportingView15 view, byte[] template,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(template);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes || template.Length > limits.MaxBytes) throw new InvalidDataException("Flow input exceeds its limit.");
        var sourceSnapshot = (byte[])source.Clone();
        var templateSnapshot = (byte[])template.Clone();
        var sourceHash = Convert.ToHexString(SHA256.HashData(sourceSnapshot)).ToLowerInvariant();
        var templateHash = Convert.ToHexString(SHA256.HashData(templateSnapshot)).ToLowerInvariant();
        var sourceType = FrenchInvoiceContext15.ReadDocumentType(sourceSnapshot);
        if (sourceType is null || !CorrectionTypes.Contains(sourceType) || !CorrectionTypes.Contains(view.InvoiceType) ||
            !string.Equals(view.SourceSha256, sourceHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The correction view is not bound to a supported source document.");
        FrenchCorrectionFlowType15.Verify(sourceSnapshot, sourceType, view);
        if ((sourceType == "262") != (view.InvoiceType == "262"))
            throw new InvalidDataException("The global-rebate view does not match the source document type.");
        var rebate = sourceType == "262" ? FrenchGlobalRebate15Mapping.ReadForFlow(sourceSnapshot) : null;
        if (rebate is not null && ((view.ContractReference is not null && view.ContractReference != rebate.PreviousInvoiceId) ||
            (view.BillingPeriodStart is not null && view.BillingPeriodStart != rebate.PreviousInvoiceDate)))
            throw new InvalidDataException("The global-rebate view conflicts with the source document.");
        if (rebate is not null && ((view.PreviousInvoiceId is not null && view.PreviousInvoiceId != rebate.PreviousInvoiceId) ||
            (view.PreviousInvoiceDate is not null && view.PreviousInvoiceDate != rebate.PreviousInvoiceDate)))
            throw new InvalidDataException("A global-rebate source has conflicting prior reference data.");
        var expectedType = rebate?.InvoiceType ?? view.InvoiceType;
        var expectedId = rebate?.PreviousInvoiceId ?? view.PreviousInvoiceId;
        var expectedDate = rebate?.PreviousInvoiceDate ?? view.PreviousInvoiceDate;
        if (string.IsNullOrWhiteSpace(view.InvoiceId) || string.IsNullOrWhiteSpace(view.Framework) ||
            (expectedId is not null && string.IsNullOrWhiteSpace(expectedId)) || ((expectedId is null) != (expectedDate is null)))
            throw new InvalidDataException("A flow 1 correction requires an invoice identity, framework and complete reference pairs.");
        var lineReferences = expectedId is null && expectedDate is null;
        if (lineReferences && (view.InvoiceType is not ("261" or "381" or "396" or "502" or "503") || view.Details is null || view.Details.Count == 0))
            throw new InvalidDataException("A flow 1 correction requires a dated preceding reference.");
        var referenceDate = expectedDate.GetValueOrDefault();
        var root = FrenchBoundedXml.Load(templateSnapshot);
        XNamespace ds = "http://www.w3.org/2000/09/xmldsig#";
        if (root.DescendantsAndSelf(ds + "Signature").Any() || root.DescendantsAndSelf(Cac + "Signature").Any())
            throw new InvalidDataException("A signed flow template must be signed again after correction mapping.");
        var isCii = root.Name == Cii + "CrossIndustryInvoice";
        var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
        var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
        if (!isCii && !isInvoice && !isCredit) throw new InvalidDataException("The flow 1 template syntax is unsupported.");
        var document = isCii ? One(root, Cii + "ExchangedDocument") : root;
        var id = isCii ? Text(One(document, Ram + "ID")) : Text(One(root, Cbc + "ID"));
        var process = isCii ? Text(One(One(One(root, Cii + "ExchangedDocumentContext"), Ram + "BusinessProcessSpecifiedDocumentContextParameter"), Ram + "ID")) : Text(One(root, Cbc + "ProfileID"));
        var type = isCii ? One(document, Ram + "TypeCode") : One(root, Cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
        var currentType = Text(type);
        if (id != view.InvoiceId || process != view.Framework || type is null || (currentType != view.InvoiceType && currentType != expectedType))
            throw new InvalidDataException("The flow 1 template does not match the correction view.");
        if (currentType != expectedType)
        {
            if (type.Nodes().Any(n => n is not XText)) throw new InvalidDataException("The target type contains unsupported content.");
            type.Value = expectedType;
        }
        if (lineReferences)
        {
            VerifyLineReferences(root, view, isCii);
        }
        else if (isCii)
        {
            var settlement = One(One(root, Cii + "SupplyChainTradeTransaction"), Ram + "ApplicableHeaderTradeSettlement") ?? throw new InvalidDataException("Missing CII settlement.");
            var references = settlement.Elements(Ram + "InvoiceReferencedDocument").Take(2).ToArray();
            if (references.Length > 1) throw new InvalidDataException("Multiple target references cannot be replaced without loss.");
            if (references.Length == 1)
            {
                var existing = references[0];
                var date = One(One(existing, Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString");
                if (Text(One(existing, Ram + "IssuerAssignedID")) != expectedId || Text(date) != referenceDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture) || (string?)date?.Attribute("format") != "102")
                    throw new InvalidDataException("The existing target reference conflicts with the correction.");
            }
            else
            {
                var reference = new XElement(Ram + "InvoiceReferencedDocument", new XElement(Ram + "IssuerAssignedID", expectedId),
                    new XElement(Ram + "FormattedIssueDateTime", new XElement(Qdt + "DateTimeString", new XAttribute("format", "102"), referenceDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture))));
                var after = new HashSet<string>(StringComparer.Ordinal) { "ProFormaInvoiceReferencedDocument", "LetterOfCreditReferencedDocument", "FactoringAgreementReferencedDocument", "FactoringListReferencedDocument", "PayableSpecifiedTradeAccountingAccount", "ReceivableSpecifiedTradeAccountingAccount", "PurchaseSpecifiedTradeAccountingAccount", "SalesSpecifiedTradeAccountingAccount", "SpecifiedTradeSettlementFinancialCard", "SpecifiedAdvancePayment", "UltimatePayeeTradeParty" };
                var next = settlement.Elements().FirstOrDefault(e => e.Name.Namespace == Ram && after.Contains(e.Name.LocalName));
                if (next is null) settlement.Add(reference); else next.AddBeforeSelf(reference);
            }
        }
        else
        {
            var references = root.Elements(Cac + "BillingReference").Take(2).ToArray();
            if (references.Length > 1) throw new InvalidDataException("Multiple target references cannot be replaced without loss.");
            if (references.Length == 1)
            {
                var existing = One(references[0], Cac + "InvoiceDocumentReference");
                if (Text(One(existing, Cbc + "ID")) != expectedId || Text(One(existing, Cbc + "IssueDate")) != referenceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    throw new InvalidDataException("The existing target reference conflicts with the correction.");
            }
            else
            {
                var reference = new XElement(Cac + "BillingReference", new XElement(Cac + "InvoiceDocumentReference",
                    new XElement(Cbc + "ID", expectedId), new XElement(Cbc + "IssueDate", referenceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
                var after = new HashSet<string>(StringComparer.Ordinal) { "DespatchDocumentReference", "ReceiptDocumentReference", "OriginatorDocumentReference", "ContractDocumentReference", "AdditionalDocumentReference", "ProjectReference", "Signature", "AccountingSupplierParty", "AccountingCustomerParty", "PayeeParty", "TaxRepresentativeParty", "Delivery", "PaymentMeans", "TaxTotal", "LegalMonetaryTotal", "InvoiceLine", "CreditNoteLine" };
                var next = root.Elements().FirstOrDefault(e => e.Name.Namespace == Cac && after.Contains(e.Name.LocalName));
                if (next is null) throw new InvalidDataException("The UBL template has no insertion point for a reference.");
                next.AddBeforeSelf(reference);
            }
        }
        var output = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        if (schema is not null)
        {
            var result = schema.CheckInvoice(output, limits);
            if (!result.Complete || !result.SchemaConformant) throw new InvalidDataException("The selected flow 1 schema rejected the projected template.");
        }
        return new(output, sourceHash, templateHash) { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256 };
    }

    private static void VerifyLineReferences(XElement root, FrenchReportingView15 view, bool cii)
    {
        var transaction = cii ? One(root, Cii + "SupplyChainTradeTransaction") : null;
        var settlement = cii ? One(transaction, Ram + "ApplicableHeaderTradeSettlement") : null;
        if (cii && settlement is null) throw new InvalidDataException("Missing CII settlement.");
        if (cii ? (settlement?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Any() : root.Elements(Cac + "BillingReference").Any())
            throw new InvalidDataException("The template has an unexpected header reference.");
        var targetLines = cii ? (transaction?.Elements(Ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray() :
            root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine").Take(10001).ToArray();
        if (targetLines.Length is 0 or > 10000 || targetLines.Length != view.Details.Count) throw new InvalidDataException("The flow 1 line set is missing or ambiguous.");
        var detailById = new Dictionary<string, FrenchReportingDetail15>(StringComparer.Ordinal);
        foreach (var detail in view.Details)
            if (detail is null || detail.AdditionalPreviousInvoiceReferences is null || detail.AdditionalPreviousInvoiceReferences.Count != 0 || string.IsNullOrWhiteSpace(detail.Id) || string.IsNullOrWhiteSpace(detail.PreviousInvoiceId) || detail.PreviousInvoiceDate is null ||
                !detailById.TryAdd(detail.Id, detail)) throw new InvalidDataException("The source line references are incomplete or ambiguous.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in targetLines)
        {
            var id = cii ? Text(One(One(line, Ram + "AssociatedDocumentLineDocument"), Ram + "LineID")) : Text(One(line, Cbc + "ID"));
            if (id is null || !seen.Add(id) || !detailById.TryGetValue(id, out var detail)) throw new InvalidDataException("A target line cannot be bound to the source view.");
            if (cii)
            {
                var refs = (One(line, Ram + "SpecifiedLineTradeSettlement")?.Elements(Ram + "InvoiceReferencedDocument") ?? []).Take(2).ToArray();
                if (refs.Length != 1) throw new InvalidDataException("A target line needs one dated preceding reference.");
                var date = One(One(refs[0], Ram + "FormattedIssueDateTime"), Qdt + "DateTimeString");
                if (Text(One(refs[0], Ram + "IssuerAssignedID")) != detail.PreviousInvoiceId ||
                    Text(date) != detail.PreviousInvoiceDate!.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture) || (string?)date?.Attribute("format") != "102")
                    throw new InvalidDataException("A target line reference conflicts with the source view.");
            }
            else
            {
                var refs = line.Elements(Cac + "BillingReference").Where(b => b.Element(Cac + "BillingReferenceLine") is null)
                    .Elements(Cac + "InvoiceDocumentReference").Where(r => r.Element(Cbc + "DocumentStatusCode") is null).Take(2).ToArray();
                if (refs.Length != 1 || Text(One(refs[0], Cbc + "ID")) != detail.PreviousInvoiceId ||
                    Text(One(refs[0], Cbc + "IssueDate")) != detail.PreviousInvoiceDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    throw new InvalidDataException("A target line reference conflicts with the source view.");
            }
        }
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (fields.Length > 1) throw new InvalidDataException("Ambiguous target field.");
        return fields.SingleOrDefault();
    }
    private static string? Text(XElement? field)
    {
        if (field?.HasElements == true) throw new InvalidDataException("Invalid target field.");
        return field is null || string.IsNullOrWhiteSpace(field.Value) ? null : field.Value;
    }
}
