// Executes the pinned FNFE 1.4.0.04 Flux 10 schema and stylesheet without fallback.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Selected upstream schema and executable rule outcomes; external business facts are not established.</summary>
public sealed record FrenchReporting14PackageResult(string Outcome, string InputSha256, bool SchemaChecked, bool RulesChecked, IReadOnlyList<Issue> Issues)
{
    /// <summary>Execution of the package does not establish full legal or business-context conformance.</summary>
    public bool FullCoverageEstablished => false;
    /// <summary>Identity of the authenticated 1.4 code-list descriptor, when supplied.</summary>
    public string? CodeListDescriptorSha256 { get; init; }
}

/// <summary>Loads the exact FNFE 1.4.0.04 Flux 10 assets from a caller-selected local directory.</summary>
public sealed class FrenchReporting14Package
{
    private const string Source = "https://github.com/fnfempe/France_RFE/archive/97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d.zip";
    private const string Transform = "Flux10.xslt";
    private const string TransformHash = "16af5027a6d515af6533ed58babdaf4feb3e0d06d9aab02782f9ac36ddb4879f";
    private static readonly RuleAsset[] Schemas =
    [
        new("xsd/ereporting.xsd", "b6e355094f08e9d90dd6bfaed42319ef490f4dc1a11b1b6b7473b9c35b27d546"),
        new("xsd/parametre.xsd", "5971f3f2080e7057a4034121703ebdf403dda0d8f0e41e33987dc432c8671bad"),
        new("xsd/payment.xsd", "bf41d73aad46efdf8a26699f6dc7777f54051d8795f85faf1272cd2095b9a048"),
        new("xsd/report.xsd", "059cea2615bca67b07df167d3e5b65d8658477f8a12a8723d3fc227f35cb8403"),
        new("xsd/transaction.xsd", "ab5139608ec5754227c37b471cdec3b7434dcb21340d9b8c8d98bfc60e6ec841")
    ];
    private readonly FrenchExchangeSchemaValidator schema;
    private readonly byte[] stylesheet;
    private readonly string stylesheetPath;
    private FrenchReporting14Package(FrenchExchangeSchemaValidator schema, byte[] stylesheet, string stylesheetPath)
    { this.schema = schema; this.stylesheet = stylesheet; this.stylesheetPath = stylesheetPath; }

    /// <summary>Verifies the pinned schema and stylesheet before capturing them for execution.</summary>
    public static FrenchReporting14Package Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = Path.GetFullPath(Path.Combine(directory, Transform));
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 16_000_000) throw new InvalidDataException("Invalid reporting stylesheet size.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(TransformHash)))
            throw new InvalidDataException("FNFE 1.4 reporting stylesheet identity mismatch.");
        var manifest = new RuleAssetManifest("FNFE-1.4.0.04-Flux10", Source, "Apache-2.0", Schemas);
        var schema = new FrenchExchangeSchemaValidator(directory, manifest, "xsd/ereporting.xsd", "Report", "");
        return new(schema, bytes, path);
    }

    /// <summary>Checks one immutable snapshot against the selected schema and original upstream stylesheet.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits = null) => Check(xml, inputLimits, null);

    /// <summary>Also checks payment currency using caller-authenticated, report-bound evidence.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, null);

    /// <summary>Also checks transaction VAT currencies with separately authenticated evidence.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, null, null);

    /// <summary>Also checks conditional invoice and transaction VAT facts bound to the report.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, null, null);

    /// <summary>Also checks the declarant against dated, caller-authenticated INSEE evidence.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, null);

    /// <summary>Also checks international invoice party registration using report-bound facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, null);

    /// <summary>Also checks seller invoice identities against caller-authenticated transmission history.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, null);

    /// <summary>Also checks the 1.4 transmission key against authenticated history.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, invoiceHistory, transmissionHistory, null, null);

    /// <summary>Also checks note subjects and authenticated environmental-tax note facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, null);

    /// <summary>Also checks dated legal field and occurrence obligations against authenticated facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, invoiceHistory, transmissionHistory, codeLists,
            ecoNoteEvidence, legalFieldsEvidence, null);

    /// <summary>Also checks dated delivery-address obligations against authenticated facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence, null);

    /// <summary>Also checks delivery-date obligations using authenticated periodic-invoice facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, invoiceHistory, transmissionHistory, codeLists,
            ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence, deliveryTimingEvidence, null);

    /// <summary>Also checks transmission timing using authenticated timestamp-basis evidence.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence,
            deliveryTimingEvidence, timeBasisEvidence, null);

    /// <summary>Also checks the timestamp creation event using caller-authenticated evidence.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence,
            vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence,
            legalFieldsEvidence, deliveryEvidence, deliveryTimingEvidence, timeBasisEvidence, creationEvidence, null);

    /// <summary>Also checks foreign identifiers using caller-authenticated source facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence, FrenchReportingForeignEvidence? foreignEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence,
            deliveryTimingEvidence, timeBasisEvidence, creationEvidence, foreignEvidence, null);

    /// <summary>Also checks margin-scheme taxable amounts against authenticated facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence, FrenchReportingForeignEvidence? foreignEvidence, FrenchReportingMarginEvidence? marginEvidence) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence,
            deliveryTimingEvidence, timeBasisEvidence, creationEvidence, foreignEvidence, marginEvidence, null);

    /// <summary>Also checks mandated and statutory invoice numbering against authenticated facts.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence, FrenchReportingForeignEvidence? foreignEvidence, FrenchReportingMarginEvidence? marginEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence) => Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence,
            invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence, registrationEvidence, invoiceHistory, transmissionHistory, codeLists,
            ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence, deliveryTimingEvidence, timeBasisEvidence, creationEvidence, foreignEvidence,
            marginEvidence, numberingEvidence, null);

    /// <summary>Also checks code membership against an independently authenticated 1.4 descriptor.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence, FrenchReportingForeignEvidence? foreignEvidence, FrenchReportingMarginEvidence? marginEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence, FrenchReporting14CodeLists? codeLists14) =>
        Check(xml, inputLimits, paymentCurrencyEvidence, taxCurrencyEvidence, invoiceEvidence, vatOptionEvidence, controlDate, declarantEvidence,
            registrationEvidence, invoiceHistory, transmissionHistory, codeLists, ecoNoteEvidence, legalFieldsEvidence, deliveryEvidence,
            deliveryTimingEvidence, timeBasisEvidence, creationEvidence, foreignEvidence, marginEvidence, numberingEvidence, codeLists14, null);

    /// <summary>Also checks caller-authenticated B2C and DEEE business context.</summary>
    public FrenchReporting14PackageResult Check(byte[] xml, XmlInputLimits? inputLimits, FrenchReportingTaxCurrencyEvidence? paymentCurrencyEvidence,
        FrenchReportingTaxCurrencyEvidence? taxCurrencyEvidence, FrenchReportingInvoiceContextEvidence? invoiceEvidence,
        FrenchReportingVatOptionEvidence? vatOptionEvidence, DateOnly? controlDate, FrenchReportingDeclarantEvidence? declarantEvidence,
        FrenchReportingRegistrationEvidence? registrationEvidence, FrenchReporting14InvoiceHistory? invoiceHistory,
        FrenchReporting14TransmissionHistory? transmissionHistory, French15CodeLists? codeLists, FrenchReportingEcoNoteEvidence? ecoNoteEvidence,
        FrenchReportingLegalFieldsEvidence? legalFieldsEvidence, FrenchReportingDeliveryEvidence? deliveryEvidence,
        FrenchReporting14DeliveryTimingEvidence? deliveryTimingEvidence, FrenchReporting14TimeBasisEvidence? timeBasisEvidence,
        FrenchReportingCreationEvidence? creationEvidence, FrenchReportingForeignEvidence? foreignEvidence, FrenchReportingMarginEvidence? marginEvidence,
        FrenchReportingNumberingEvidence? numberingEvidence, FrenchReporting14CodeLists? codeLists14, FrenchReporting14BusinessEvidence? businessEvidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var limits = inputLimits ?? new XmlInputLimits();
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes)
            throw new ArgumentOutOfRangeException(nameof(inputLimits));
        if (xml.Length > limits.MaxBytes)
            return new("incomplete", "", false, false, [new Issue("france-reporting-1.4", "information", "The report exceeds the configured byte limit.")]);
        var snapshot = (byte[])xml.Clone();
        var digest = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant();
        // The constructor uses a compiled-in pinned manifest rather than a descriptor.
        // Check validates the configured Report root and captured schema set directly.
        var xsd = schema.Check(snapshot, limits);
        if (!xsd.Complete) return new("incomplete", digest, false, false, xsd.Issues);
        if (!xsd.SchemaConformant) return new("rejected", digest, true, false, xsd.Issues);
        var currency = CheckPaymentCurrencies(snapshot, digest, limits, paymentCurrencyEvidence);
        var taxCurrency = CheckTransactionTaxCurrencies(snapshot, digest, limits, taxCurrencyEvidence);
        var context = CheckConditionalVat(snapshot, digest, limits, controlDate, invoiceEvidence, vatOptionEvidence);
        var registration = CheckInvoiceRegistrations(snapshot, digest, limits, registrationEvidence);
        var foreign = FrenchReporting14ForeignIdentity.Check(snapshot, digest, limits, foreignEvidence);
        var margin = CheckMarginFacts(snapshot, limits, marginEvidence);
        var invoiceDuplicates = CheckInvoiceHistory(snapshot, digest, limits, invoiceHistory);
        var numbering = CheckInvoiceNumbering(snapshot, digest, limits, invoiceHistory, numberingEvidence);
        var transmissionDuplicates = FrenchReporting14TransmissionHistoryCheck.Check(snapshot, digest, limits, transmissionHistory);
        var noteSubjects = CheckInvoiceNotes(snapshot, limits, ecoNoteEvidence);
        var codeMembership = FrenchReporting14CodeMembership.Check(snapshot, limits, codeLists14);
        var legacyListIssues = codeLists is null ? Array.Empty<Issue>() : [new Issue("france-reporting-1.4", "information", "A 1.5 code-list descriptor cannot establish 1.4 list membership.")];
        var legalFields = CheckLegalFields(snapshot, limits, controlDate, legalFieldsEvidence);
        var mandatoryFields = CheckMandatoryInvoiceFields(snapshot, limits, controlDate);
        var controlDates = FrenchReporting14ControlDates.Check(snapshot, digest, limits, controlDate, timeBasisEvidence);
        var calendarDates = FrenchReporting14CalendarDates.Check(snapshot, limits);
        var transmissionNames = FrenchReporting14TransmissionNames.Check(snapshot, limits);
        var semanticText = FrenchReporting14SemanticText.Check(snapshot, limits);
        var ratePositions = FrenchReporting14RatePositions.Check(snapshot, limits);
        var taxCoherence = FrenchReporting14TaxCoherence.Check(snapshot, limits);
        var exemptions = FrenchReporting14Exemptions.Check(snapshot, limits);
        var business = FrenchReporting14BusinessContext.Check(snapshot, digest, limits, businessEvidence);
        var references = CheckInvoiceReferences(snapshot, limits);
        FrenchReporting15Result creation;
        using (FrenchBoundedXml.UseLimits(limits))
        {
            var checkedCreation = FrenchReporting15Creation.Check(snapshot, creationEvidence);
            creation = new(checkedCreation.Complete, checkedCreation.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        var delivery = CheckDeliveryAddress(snapshot, limits, controlDate, deliveryEvidence);
        var deliveryTiming = FrenchReporting14DeliveryTimingCheck.Check(snapshot, digest, limits, deliveryTimingEvidence);
        // The 1.4 annex gives G6.26 an explicit start date and requires INSEE evidence.
        FrenchReporting15Result declarant;
        if (controlDate is null)
            declarant = new(false, [new Issue("france-reporting-1.4", "information", "A control date and authenticated declarant INSEE evidence are required to assess G6.26.", "FR-PPF-G6-26")]);
        else
        {
            using var evidenceScope = FrenchBoundedXml.UseLimits(limits);
            var checkedDeclarant = FrenchReporting15Declarant.Check(snapshot, controlDate.Value, declarantEvidence);
            declarant = new(checkedDeclarant.Complete, checkedDeclarant.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        // Preserve a decisive error even when combined diagnostics are truncated.
        var supplemental = xsd.Issues.Concat(currency.Issues).Concat(taxCurrency.Issues).Concat(context.Issues).Concat(registration.Issues).Concat(foreign.Issues).Concat(margin.Issues).Concat(invoiceDuplicates.Issues).Concat(numbering.Issues).Concat(transmissionDuplicates.Issues).Concat(noteSubjects.Issues).Concat(codeMembership.Issues).Concat(legacyListIssues).Concat(legalFields.Issues).Concat(mandatoryFields.Issues).Concat(controlDates.Issues).Concat(calendarDates.Issues).Concat(transmissionNames.Issues).Concat(semanticText.Issues).Concat(ratePositions.Issues).Concat(taxCoherence.Issues).Concat(exemptions.Issues).Concat(business.Issues).Concat(references.Issues).Concat(creation.Issues).Concat(delivery.Issues).Concat(deliveryTiming.Issues).Concat(declarant.Issues).ToArray();
        try
        {
            var engine = new SaxonSchematron(40_000_000, limits);
            var stylesheetUri = new Uri(stylesheetPath).AbsoluteUri;
            var report = engine.EvaluateSnapshot(snapshot, stylesheetPath, new Dictionary<string, byte[]> { [stylesheetUri] = stylesheet });
            XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
            if (report.Root?.Name != svrl + "schematron-output") throw new InvalidDataException("Invalid SVRL output.");
            var issues = supplemental.Take(998).ToList();
            var decisive = supplemental.FirstOrDefault(i => i.Severity == "error");
            var truncated = supplemental.Length > 998;
            var processed = 0;
            XElement? taxRoot = null;
            foreach (var item in report.Descendants().Where(x => x.Name == svrl + "failed-assert" || x.Name == svrl + "successful-report"))
            {
                // Once truncation already preserves a decisive error, further
                // output cannot change the outcome; limit reconciliation work.
                if (truncated && decisive is not null) break;
                if (++processed > 10000) { truncated = true; break; }
                var flag = ((string?)item.Attribute("flag") ?? (string?)item.Attribute("role") ?? "").ToLowerInvariant();
                var severity = flag is "warning" or "warn" ? "warning" : flag is "information" or "info" ? "information" : "error";
                var message = item.Element(svrl + "text")?.Value ?? item.Value;
                var rule = (string?)item.Attribute("id");
                if (severity == "error" && message.StartsWith("[G1.53]", StringComparison.Ordinal))
                {
                    var allowed = false;
                    try
                    {
                        using var reconciliationScope = FrenchBoundedXml.UseLimits(limits);
                        taxRoot ??= FrenchBoundedXml.Load(snapshot);
                        allowed = FrenchReporting14TaxCoherence.AnnexAllows(taxRoot, item);
                    }
                    catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
                    if (allowed)
                    {
                        severity = "information";
                        rule = "FR-PPF-G1-53";
                        message = "The original stylesheet reports a G1.53 failure, but exact decimal arithmetic is within the annex tolerance. " + message;
                    }
                }
                if (severity == "error" && message.StartsWith("[G6.25]", StringComparison.Ordinal))
                {
                    var allowed = false;
                    try
                    {
                        using var reconciliationScope = FrenchBoundedXml.UseLimits(limits);
                        taxRoot ??= FrenchBoundedXml.Load(snapshot);
                        allowed = FrenchReporting14PeriodConflict.AnnexAllows(taxRoot, item);
                    }
                    catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
                    if (allowed)
                    {
                        severity = "information";
                        rule = "FR-PPF-G6-20";
                        message = "The original stylesheet rejects an equal invoice-period boundary, which the 1.4 annex permits under G6.20. " + message;
                    }
                }
                if (severity == "error" && message.StartsWith("[G1.16]", StringComparison.Ordinal))
                {
                    var allowed = false;
                    try
                    {
                        using var reconciliationScope = FrenchBoundedXml.UseLimits(limits);
                        taxRoot ??= FrenchBoundedXml.Load(snapshot);
                        allowed = FrenchReporting14PaymentSignConflict.AnnexAllows(taxRoot, item);
                    }
                    catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
                    if (allowed)
                    {
                        severity = "information";
                        rule = "FR-PPF-G7-07";
                        message = "The original stylesheet rejects a signed payment amount, which the 1.4 annex permits under G7.07. " + message;
                    }
                }
                if (severity == "error" && message.StartsWith("[G1.55]", StringComparison.Ordinal))
                {
                    var allowed = false;
                    try
                    {
                        using var reconciliationScope = FrenchBoundedXml.UseLimits(limits);
                        taxRoot ??= FrenchBoundedXml.Load(snapshot);
                        allowed = FrenchReporting14PriceRounding.AnnexAllows(taxRoot, item);
                    }
                    catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { }
                    if (allowed)
                    {
                        severity = "information";
                        rule = "FR-PPF-G1-55";
                        message = "The original stylesheet reports a G1.55 failure, but exact decimal arithmetic is within the annex tolerance. " + message;
                    }
                }
                var issue = new Issue("france-reporting-1.4", severity, message, rule)
                    { Location = (string?)item.Attribute("location"), Test = (string?)item.Attribute("test") };
                if (issue.Severity == "error") decisive ??= issue;
                if (issues.Count < 998) issues.Add(issue);
                else truncated = true;
            }
            if (decisive is not null && !issues.Contains(decisive)) issues.Add(decisive);
            if (truncated) issues.Add(new Issue("france-reporting-1.4", "information", "Combined diagnostics were truncated at 1000 entries."));
            return new(decisive is not null ? "rejected" : "incomplete", digest, true, !truncated, issues.AsReadOnly())
                { CodeListDescriptorSha256 = codeLists14?.DescriptorSha256 };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException or StackOverflowException))
        {
            var issues = supplemental.Take(998).ToList();
            var decisive = supplemental.FirstOrDefault(i => i.Severity == "error");
            if (decisive is not null && !issues.Contains(decisive)) issues.Add(decisive);
            if (supplemental.Length > 998)
                issues.Add(new Issue("france-reporting-1.4", "information", "The pinned reporting stylesheet could not be executed; combined diagnostics were truncated at 1000 entries."));
            else issues.Add(new Issue("france-reporting-1.4", "information", "The pinned reporting stylesheet could not be executed."));
            return new(decisive is not null ? "rejected" : "incomplete", digest, true, false, issues.AsReadOnly())
                { CodeListDescriptorSha256 = codeLists14?.DescriptorSha256 };
        }
    }
    // CurrencyCode is optional in the 1.4 XSD, so its absence cannot prove EUR.
    private static FrenchReporting15Result CheckPaymentCurrencies(byte[] xml, string hash, XmlInputLimits limits, FrenchReportingTaxCurrencyEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var stale = evidence is not null && (evidence.CurrencyByGroup is null || evidence.CurrencyByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase));
            if (stale) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("PaymentsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
                return complete ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Payment currency evidence is not applicable.", "FR-PPF-G6-27")]);
            }
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (!stale && evidence?.CurrencyByGroup?.Keys.Any(i => i < 0 || i >= groups.Length) == true) complete = false;
            var count = 0;
            for (var index = 0; index < groups.Length; index++)
            {
                string? supplied = null;
                if (!stale) evidence?.CurrencyByGroup?.TryGetValue(index, out supplied);
                if (supplied is not null && (supplied.Length != 3 || supplied.Any(c => c is < 'A' or > 'Z'))) { complete = false; continue; }
                foreach (var subtotal in groups[index].Elements("Payment").Elements("SubTotals"))
                {
                    if (++count > 10000 || issues.Count >= 998) { complete = false; break; }
                    var values = subtotal.Elements("CurrencyCode").Take(2).ToArray();
                    if (values.Length > 1 || values.Any(v => v.HasElements || v.Attributes().Any(a => !a.IsNamespaceDeclaration))) { complete = false; continue; }
                    var embedded = values.SingleOrDefault()?.Value;
                    if (stale || embedded is not null && supplied is not null && embedded != supplied) { complete = false; continue; }
                    var currency = embedded ?? supplied;
                    if (currency is null) { complete = false; continue; }
                    if (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z')) { complete = false; continue; }
                    if (currency != "EUR")
                        issues.Add(new Issue("france-reporting-1.4", "error", "The payment amount must be expressed in euros.", "FR-PPF-G6-27"));
                }
                if (count > 10000 || issues.Count >= 998) break;
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Payment amount currency is missing, ambiguous or not bound to this report.", "FR-PPF-G6-27"));
        return new(complete, issues.AsReadOnly());
    }

    // TT-83 has no currency attribute in the pinned XSD. Its denomination
    // must come from independently authenticated facts, not TT-78.
    private static FrenchReporting15Result CheckTransactionTaxCurrencies(byte[] xml, string hash, XmlInputLimits limits, FrenchReportingTaxCurrencyEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var stale = evidence is not null && (evidence.CurrencyByGroup is null || evidence.CurrencyByGroup.Count > 10000 ||
                !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase));
            if (stale) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
                return complete ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Transaction tax currency evidence is not applicable.", "FR-PPF-G6-23")]);
            }
            if (reports.Length != 1) throw new InvalidDataException();
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
            if (groups.Length is 0 or > 10000) throw new InvalidDataException();
            if (!stale && evidence?.CurrencyByGroup?.Keys.Any(i => i < 0 || i >= groups.Length) == true) complete = false;
            for (var index = 0; index < groups.Length; index++)
            {
                var group = groups[index];
                var totals = group.Name == XName.Get("Invoice") ? group.Elements("MonetaryTotal").Elements("TaxAmount").Take(2).ToArray() : group.Elements("TaxTotal").Take(2).ToArray();
                if (totals.Length != 1 || totals[0].HasElements || totals[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("CurrencyCode"))) { complete = false; continue; }
                var embedded = (string?)totals[0].Attribute("CurrencyCode");
                string? supplied = null;
                if (!stale) evidence?.CurrencyByGroup?.TryGetValue(index, out supplied);
                if (stale || supplied is not null && (supplied.Length != 3 || supplied.Any(c => c is < 'A' or > 'Z')) ||
                    embedded is not null && supplied is not null && embedded != supplied) { complete = false; continue; }
                var currency = embedded ?? supplied;
                if (currency is null || currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z')) { complete = false; continue; }
                if (currency != "EUR")
                    issues.Add(new Issue("france-reporting-1.4", "error", "The transaction VAT total must be expressed in euros.", "FR-PPF-G6-23"));
                if (issues.Count >= 998) { complete = false; break; }
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Transaction VAT currency is missing, ambiguous or not bound to this report.", "FR-PPF-G6-23"));
        return new(complete, issues.AsReadOnly());
    }

    // These rules explicitly depend on business facts that cannot be read from XML.
    private static FrenchReporting15Result CheckConditionalVat(byte[] xml, string hash, XmlInputLimits limits, DateOnly? controlDate,
        FrenchReportingInvoiceContextEvidence? invoiceEvidence, FrenchReportingVatOptionEvidence? optionEvidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var invoiceBound = invoiceEvidence?.ByGroup is { Count: <= 10000 } && string.Equals(invoiceEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            var optionBound = optionEvidence?.ByGroup is { Count: <= 10000 } && string.Equals(optionEvidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            if (invoiceEvidence is not null && !invoiceBound || optionEvidence is not null && !optionBound) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (invoiceEvidence is not null || optionEvidence is not null) complete = false;
            }
            else
            {
                if (reports.Length != 1) throw new InvalidDataException();
                var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
                if (groups.Length is 0 or > 10000) throw new InvalidDataException();
                if (invoiceBound && invoiceEvidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice")) ||
                    optionBound && optionEvidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Transactions"))) complete = false;
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    if (group.Name == XName.Get("Invoice"))
                    {
                        FrenchReportingInvoiceContext? fact = null;
                        if (invoiceBound) invoiceEvidence!.ByGroup.TryGetValue(index, out fact);
                        var types = group.Elements("TypeCode").Take(2).ToArray();
                        if (types.Length != 1 || types[0].HasElements) complete = false;
                        else if (types[0].Value is "386" or "500")
                        {
                            if (fact?.DepositDateKnownAndDifferent is null) complete = false;
                            else if (fact.DepositDateKnownAndDifferent == true && !group.Elements("DueDate").Any(d => !string.IsNullOrWhiteSpace(d.Value)))
                                issues.Add(new Issue("france-reporting-1.4", "error", "A known different advance payment date requires a due date.", "FR-PPF-G1-18"));
                        }
                        var processes = group.Elements("BusinessProcess").Take(2).ToArray();
                        var identifiers = processes.Length == 1 ? processes[0].Elements("ID").Take(2).ToArray() : [];
                        var framework = identifiers.Length == 1 && !identifiers[0].HasElements ? identifiers[0].Value : null;
                        var service = framework is "S1" or "S2" or "S4" or "S5" or "S6" or "S7" or "M1" or "M2" or "M4";
                        var goods = framework is "B1" or "B2" or "B4" or "B7";
                        var codes = group.Elements("TaxDueDateTypeCode").Take(2).ToArray();
                        if (!service && !goods || codes.Length > 1 || codes.Any(c => c.HasElements)) complete = false;
                        else if (service && fact?.SellerOptedForDebits is null) complete = false;
                        else if (service && fact?.SellerOptedForDebits == true && (codes.Length == 0 || codes[0].Value is not ("5" or "3")))
                            issues.Add(new Issue("france-reporting-1.4", "error", "The declared VAT-on-debits option requires the applicable due-date code.", "FR-PPF-G1-44"));
                        // G6.11 is a separate dated legal obligation, independent of G1.44's supply type.
                        if (controlDate is null) complete = false;
                        else if (controlDate >= new DateOnly(2026, 9, 1))
                        {
                            if (codes.Length > 1 || codes.Any(c => c.HasElements) || fact?.VatDueDateLegallyRequired is null) complete = false;
                            else if (fact.VatDueDateLegallyRequired == true && (codes.Length == 0 || string.IsNullOrWhiteSpace(codes[0].Value)))
                                issues.Add(new Issue("france-reporting-1.4", "error", "The legally required VAT due-date code is missing.", "FR-PPF-G6-11"));
                        }
                    }
                    else
                    {
                        FrenchReportingVatOptionContext? fact = null;
                        if (optionBound) optionEvidence!.ByGroup.TryGetValue(index, out fact);
                        var categories = group.Elements("CategoryCode").Take(2).ToArray();
                        if (categories.Length != 1 || categories[0].HasElements) { complete = false; continue; }
                        if (categories[0].Value == "TPS1" && fact?.IsServiceOrMixed == false) { complete = false; continue; }
                        var service = categories[0].Value == "TPS1" ? true : fact?.IsServiceOrMixed;
                        if (service == false || fact?.SellerOptedForDebits == false) continue;
                        if (service is null || fact?.SellerOptedForDebits is null) { complete = false; continue; }
                        var codes = group.Elements("TaxDueDateTypeCode").Take(2).ToArray();
                        if (codes.Length > 1 || codes.Any(c => c.HasElements)) complete = false;
                        else if (codes.Length == 0 || string.IsNullOrWhiteSpace(codes[0].Value))
                            issues.Add(new Issue("france-reporting-1.4", "error", "A service transaction with VAT on debits requires the due-date option.", "FR-PPF-G1-67"));
                    }
                    if (issues.Count >= 998) { complete = false; break; }
                }
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Conditional invoice and VAT facts are missing, ambiguous or not bound to this report."));
        return new(complete, issues.AsReadOnly());
    }

    // G1.65/G1.66 apply to international invoices; the caller authenticates VAT liability and registry facts.
    private static FrenchReporting15Result CheckInvoiceRegistrations(byte[] xml, string hash, XmlInputLimits limits, FrenchReportingRegistrationEvidence? evidence)
    {
        var issues = new List<Issue>();
        var complete = true;
        try
        {
            var bound = evidence?.ByGroup is { Count: <= 10000 } && string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase);
            if (evidence is not null && !bound) complete = false;
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
            {
                if (evidence is not null) complete = false;
            }
            else
            {
                if (reports.Length != 1) throw new InvalidDataException();
                var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(10001).ToArray();
                if (groups.Length is 0 or > 10000) throw new InvalidDataException();
                if (bound && evidence!.ByGroup.Keys.Any(i => i < 0 || i >= groups.Length || groups[i].Name != XName.Get("Invoice"))) complete = false;
                for (var index = 0; index < groups.Length; index++)
                {
                    var group = groups[index];
                    if (group.Name != XName.Get("Invoice")) continue;
                    FrenchReportingRegistrationContext? context = null;
                    if (bound) evidence!.ByGroup.TryGetValue(index, out context);
                    if (context?.AggregateIsB2C is not null || context?.AggregateSellerSiren is not null || context?.AggregateSellerSirenPresent is not null || context?.AggregateSellerBinding is not null) complete = false;
                    CheckParty("Seller", context?.Seller, "FR-PPF-G1-65");
                    CheckParty("Buyer", context?.Buyer, "FR-PPF-G1-66");
                    if (issues.Count >= 998) { complete = false; break; }
                    void CheckParty(string name, FrenchReportingRegistrationParty? fact, string rule)
                    {
                        if (fact?.SubjectToFrenchVat == false)
                        {
                            if (fact.AssessedSiren is not null || fact.ReportedSirenKnownToInsee is not null) complete = false;
                            return;
                        }
                        if (fact?.SubjectToFrenchVat is null) { complete = false; return; }
                        var parties = group.Elements(name).Take(2).ToArray();
                        var ids = parties.Elements("CompanyId").Take(2).ToArray();
                        if (parties.Length > 1 || ids.Length > 1 || ids.Any(id => id.HasElements || id.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != XName.Get("schemeId"))))
                        { complete = false; return; }
                        if (ids.Length == 0 || (string?)ids[0].Attribute("schemeId") != "0002" || ids[0].Value.Length != 9 || ids[0].Value.Any(c => c is < '0' or > '9'))
                        {
                            issues.Add(new Issue("france-reporting-1.4", "error", $"The {name.ToLowerInvariant()} subject to French VAT requires a SIREN.", rule));
                            if (fact.AssessedSiren is not null || fact.ReportedSirenKnownToInsee is not null) complete = false;
                            return;
                        }
                        if (fact.AssessedSiren is not null && fact.AssessedSiren != ids[0].Value) { complete = false; return; }
                        if (fact.ReportedSirenKnownToInsee is null) complete = false;
                        else if (fact.ReportedSirenKnownToInsee == false)
                            issues.Add(new Issue("france-reporting-1.4", "error", $"The reported {name.ToLowerInvariant()} SIREN is not known to INSEE according to the supplied evidence.", rule));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException) { complete = false; }
        if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "International invoice registration facts are missing, ambiguous or not bound to this report."));
        return new(complete, issues.AsReadOnly());
    }

    // G1.42 requires the seller's complete historical lookup, which XML cannot establish.
    private static FrenchReporting15Result CheckInvoiceHistory(byte[] xml, string hash, XmlInputLimits limits, FrenchReporting14InvoiceHistory? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice history is not applicable to a payment report.", "FR-PPF-G1-42")]);
            if (reports.Length != 1) throw new InvalidDataException();
            if (!reports[0].Elements("Invoice").Any())
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice history has no invoice subject.", "FR-PPF-G1-42")]);
            if (evidence is null || !string.Equals(evidence.InputSha256, hash, StringComparison.OrdinalIgnoreCase) || evidence.PriorInvoices is { Count: > 100000 })
                return new(false, [new Issue("france-reporting-1.4", "information", "Seller declaration and invoice history require report-bound evidence.", "FR-PPF-G1-42")]);
            var complete = true;
            IReadOnlyCollection<FrenchInvoiceIdentity>? history = null;
            if (evidence.PriorInvoices is not null)
            {
                var valid = new List<FrenchInvoiceIdentity>();
                foreach (var item in evidence.PriorInvoices)
                {
                    if (item is null || item.InvoiceNumber is null || !FrenchPaymentReporting15Validator.ValidInvoiceId(item.InvoiceNumber) ||
                        item.InvoiceYear is < 2000 or > 2099 || item.SellerSiren is not { Length: 9 } || item.SellerSiren.Any(c => c is < '0' or > '9'))
                    { complete = false; continue; }
                    valid.Add(item);
                }
                history = valid;
            }
            var result = FrenchTransactionReporting15Validator.CheckDuplicates(xml, evidence.SellerDeclaration, history);
            var issues = result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToList();
            if (!complete) issues.Add(new Issue("france-reporting-1.4", "information", "Some historical invoice identities are malformed.", "FR-PPF-G1-42"));
            return new(complete && result.Complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Invoice history could not be assessed unambiguously.", "FR-PPF-G1-42")]);
        }
    }

    // The 1.4 annex identifies the BLU wording by external environmental-tax facts.
    private static FrenchReporting15Result CheckInvoiceNotes(byte[] xml, XmlInputLimits limits, FrenchReportingEcoNoteEvidence? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice note evidence is not applicable to a payment report.", "FR-PPF-G1-52")]);
            if (reports.Length != 1) throw new InvalidDataException();
            var ecoNotes = FrenchTransactionReporting15Validator.CheckEcoNotes(xml, evidence);
            return new(ecoNotes.Complete, ecoNotes.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Invoice note facts could not be assessed unambiguously.", "FR-PPF-G1-52")]);
        }
    }

    // The 1.4 annex gives G6.14/G6.15 dated obligations depending on external legal facts.
    private static FrenchReporting15Result CheckLegalFields(byte[] xml, XmlInputLimits limits, DateOnly? controlDate, FrenchReportingLegalFieldsEvidence? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice legal-field evidence is not applicable to a payment report.")]);
            if (reports.Length != 1) throw new InvalidDataException();
            if (!reports[0].Elements("Invoice").Any())
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Legal-field evidence has no invoice subject.")]);
            if (controlDate is null)
                return new(false, [new Issue("france-reporting-1.4", "information", "A control date is required to assess dated legal-field obligations.")]);
            var fields = FrenchTransactionReporting15Validator.CheckLegalHeaderFields(xml, controlDate.Value, evidence);
            var occurrences = FrenchTransactionReporting15Validator.CheckLegalOccurrences(xml, controlDate.Value, evidence);
            var issues = fields.Issues.Concat(occurrences.Issues).Select(i => i with { Stage = "france-reporting-1.4" }).Take(1001).ToArray();
            var truncated = issues.Length > 1000;
            if (truncated) issues = [.. issues.Take(999), new Issue("france-reporting-1.4", "information", "Legal-field diagnostics exceeded the output limit.")];
            return new(fields.Complete && occurrences.Complete && !truncated, Array.AsReadOnly(issues));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Legal-field obligations could not be assessed unambiguously.")]);
        }
    }

    // G6.30 depends on separately authenticated address and supply facts.
    private static FrenchReporting15Result CheckDeliveryAddress(byte[] xml, XmlInputLimits limits, DateOnly? controlDate, FrenchReportingDeliveryEvidence? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Delivery evidence is not applicable to a payment report.", "FR-PPF-G6-30")]);
            if (reports.Length != 1) throw new InvalidDataException();
            if (!reports[0].Elements("Invoice").Any())
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Delivery evidence has no invoice subject.", "FR-PPF-G6-30")]);
            if (controlDate is null)
                return new(false, [new Issue("france-reporting-1.4", "information", "A control date is required to assess delivery-address obligations.", "FR-PPF-G6-30")]);
            var result = FrenchTransactionReporting15Validator.CheckDelivery(xml, controlDate.Value, evidence);
            return new(result.Complete, result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Delivery-address obligations could not be assessed unambiguously.", "FR-PPF-G6-30")]);
        }
    }

    // The pinned XSD makes the seller address group optional, while TT-35 is
    // mandatory under G6.08 from 2026-09-01 in the supplied 1.4 annex.
    private static FrenchReporting15Result CheckMandatoryInvoiceFields(byte[] xml, XmlInputLimits limits, DateOnly? controlDate)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0) return new(true, []);
            if (reports.Length != 1) throw new InvalidDataException();
            if (!reports[0].Elements("Invoice").Any()) return new(true, []);
            if (controlDate is null)
                return new(false, [new Issue("france-reporting-1.4", "information", "A control date is required to assess mandatory invoice fields.", "FR-PPF-G6-08")]);
            var result = FrenchTransactionReporting15Validator.CheckMandatoryFields(xml, controlDate.Value);
            return new(result.Complete, result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Mandatory invoice fields could not be assessed unambiguously.", "FR-PPF-G6-08")]);
        }
    }

    // TMA1 amounts require external economic and rounding facts, not inference from XML.
    private static FrenchReporting15Result CheckMarginFacts(byte[] xml, XmlInputLimits limits, FrenchReportingMarginEvidence? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Margin evidence is not applicable to a payment report.", "FR-PPF-G1-57")]);
            if (reports.Length != 1) throw new InvalidDataException();
            var result = FrenchTransactionReporting15Validator.CheckMargin(xml, evidence);
            return new(result.Complete, result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Margin facts could not be assessed unambiguously.", "FR-PPF-G1-57")]);
        }
    }

    // Mandate status and statutory numbering compliance cannot be derived from one XML report.
    private static FrenchReporting15Result CheckInvoiceNumbering(byte[] xml, string hash, XmlInputLimits limits, FrenchReporting14InvoiceHistory? history, FrenchReportingNumberingEvidence? evidence)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice numbering evidence is not applicable to a payment report.", "FR-PPF-G1-42")]);
            if (reports.Length != 1) throw new InvalidDataException();
            if (!reports[0].Elements("Invoice").Any())
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice numbering evidence has no invoice subject.", "FR-PPF-G1-42")]);
            if (history is null || !string.Equals(history.InputSha256, hash, StringComparison.OrdinalIgnoreCase))
                return new(false, [new Issue("france-reporting-1.4", "information", "The declaration role for invoice numbering is unknown.", "FR-PPF-G1-42")]);
            if (!history.SellerDeclaration)
                return evidence is null ? new(true, []) : new(false, [new Issue("france-reporting-1.4", "information", "Invoice numbering evidence does not apply to a non-seller declaration.", "FR-PPF-G1-42")]);
            var result = FrenchTransactionReporting15Validator.CheckNumbering(xml, evidence);
            return new(result.Complete, result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Invoice numbering facts could not be assessed unambiguously.", "FR-PPF-G1-42")]);
        }
    }


    // The header reference ID is required by the XSD; the line reference ID
    // is optional there. This also checks meaningful values and ambiguity.
    private static FrenchReporting15Result CheckInvoiceReferences(byte[] xml, XmlInputLimits limits)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(xml);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (reports.Length == 0) return new(true, []);
            if (reports.Length != 1) throw new InvalidDataException();
            var result = FrenchTransactionReporting15Validator.CheckReferences(xml);
            return new(result.Complete, result.Issues.Select(i => i with { Stage = "france-reporting-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-reporting-1.4", "information", "Invoice references could not be assessed unambiguously.", "FR-PPF-G1-32")]);
        }
    }

}
