// Exposes the SDK entry points for invoice operations.

using EInvoice.SDK.Invoices;
using EInvoice.SDK.Batch;
using EInvoice.SDK.Rendering;
using EInvoice.SDK.Hybrid;
using System.Globalization;
using EInvoice.Validation;
using System.Security.Cryptography;

namespace EInvoice.SDK;

/// <summary>Public entry point for parsing, serialization, conversion and rule-package validation.</summary>
public sealed class EInvoiceSdk
{
    private readonly ProfileRuleRegistry rules;
    private readonly Validator validator;
    private readonly SaxonSchematron? defaultEngine;

    public EInvoiceSdk(ProfileRuleRegistry rules, Validator? validator = null)
    {
        this.rules = rules ?? throw new ArgumentNullException(nameof(rules));
        if (validator is null)
        {
            defaultEngine = new SaxonSchematron();
            this.validator = new Validator(defaultEngine);
        }
        else
            this.validator = validator;
    }

    public static EInvoiceSdk FromRulePackage(string trustedPackageRoot) =>
        new(PortableRulePackage.Load(trustedPackageRoot));

    /// <summary>Load a package whose exact manifest bytes are authenticated by an externally trusted key.</summary>
    public static EInvoiceSdk FromSignedRulePackage(string packageRoot, RSA trustedPublicKey, byte[] signature) =>
        new(PortableRulePackage.LoadSigned(packageRoot, trustedPublicKey, signature));

    /// <summary>Precompile registered stylesheets for the default Saxon validator.</summary>
    public void Prewarm() => rules.Prewarm(defaultEngine ?? new SaxonSchematron());

    public InvoiceReadResult Read(byte[] xml) => InvoiceXml.Read(xml);

    /// <summary>Reads an invoice under caller-selected bounded XML and supporting-document limits.</summary>
    public InvoiceReadResult Read(byte[] xml, InvoiceReadLimits limits) => InvoiceXml.Read(xml, limits);

    internal XmlInputLimits InputLimits => validator.InputLimits;

    public byte[] Write(InvoiceDocument document) => InvoiceXml.Write(document);

    /// <summary>Writes an invoice under explicit XML and supporting-document limits.</summary>
    public byte[] Write(InvoiceDocument document, InvoiceReadLimits limits) => InvoiceXml.Write(document, limits);

    /// <summary>Renders invoice XML for reading and printing; this does not validate business rules.</summary>
    public InvoiceHtmlResult RenderHtml(byte[] xml, CultureInfo? culture = null) => InvoiceHtmlRenderer.RenderXml(xml, culture);

    /// <summary>Renders the XML extracted by a configured hybrid reader, without evaluating invoice business rules.</summary>
    public InvoiceHtmlResult RenderHybridHtml(byte[] pdf, HybridInvoiceReader reader, CultureInfo? culture = null) => InvoiceHtmlRenderer.RenderHybrid(pdf, reader, culture);

    public InvoiceConversionResult Convert(byte[] xml, InvoiceSyntax targetSyntax, bool allowLossy = false) =>
        InvoiceConverter.Convert(xml, targetSyntax, allowLossy);

    /// <summary>Converts under explicit XML and attachment limits.</summary>
    public InvoiceConversionResult Convert(byte[] xml, InvoiceSyntax targetSyntax, bool allowLossy, InvoiceReadLimits limits) =>
        InvoiceConverter.Convert(xml, targetSyntax, allowLossy, limits);

    /// <summary>Calculate amounts from quantities, prices and explicit adjustments before profile validation.</summary>
    public InvoiceDocument Calculate(InvoiceDocument document) => InvoiceCalculator.Calculate(document);

    public IReadOnlyList<Issue> CheckArithmetic(InvoiceDocument document, int currencyScale = 2) =>
        InvoiceArithmetic.Check(document, currencyScale);

    public Result Validate(byte[] xml, string ruleVersion) => rules.Validate(xml, ruleVersion, validator);

    /// <summary>Prepares a versioned JSON invoice and returns XML only after trusted rule validation succeeds.</summary>
    public InvoiceWriteResult IssueJson(byte[] json, string ruleVersion)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleVersion);
        try
        {
            var xml = InvoiceJson.PrepareXml(InvoiceJson.Read(json));
            var result = Validate(xml, ruleVersion);
            return new(result.IsValid ? xml : null, result);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException or OverflowException or System.Xml.XmlException or NullReferenceException)
        {
            return new(null, new Result([new Issue("issuance", "error", "Invoice input could not be prepared or validated.")], false));
        }
    }

    /// <summary>Returns the profile identities and rule versions in this SDK's registry snapshot.</summary>
    public IReadOnlyList<(ProfileIdentity Identity, string Version)> AvailableProfiles => rules.Registrations;

    public IReadOnlyList<ProfileRuleRegistration> AvailableProfileRegistrations => rules.RegistrationDetails;

    /// <summary>Lists SDK adapters; PDF and transport adapters require caller-provided configuration.</summary>
    public RuntimeCapabilities GetCapabilities() => new(
        ["1"], ["UblInvoice", "UblCreditNote", "CrossIndustryInvoice"], AvailableProfileRegistrations,
        ["QpdfHybridBackend", "QpdfHybridWriter", "VeraPdfValidator", "GhostscriptPdfA3Converter", "PdftotextInvoiceExtractor"],
        ["Peppol.Client"]);

    /// <summary>Create an optional bounded streaming batch validator.</summary>
    public InvoiceBatchValidator CreateBatchValidator(BatchValidationOptions? options = null) => new(this, options);

    /// <summary>Create a bounded JSON invoice batch issuer.</summary>
    public InvoiceBatchIssuer CreateBatchIssuer(BatchValidationOptions? options = null) => new(this, options);
}
