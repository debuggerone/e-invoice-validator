// Exposes the SDK entry points for invoice operations.

using EInvoice.SDK.Invoices;
using EInvoice.SDK.Batch;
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

    public byte[] Write(InvoiceDocument document) => InvoiceXml.Write(document);

    public InvoiceConversionResult Convert(byte[] xml, InvoiceSyntax targetSyntax, bool allowLossy = false) =>
        InvoiceConverter.Convert(xml, targetSyntax, allowLossy);

    /// <summary>Calculate amounts from quantities, prices and explicit adjustments before profile validation.</summary>
    public InvoiceDocument Calculate(InvoiceDocument document) => InvoiceCalculator.Calculate(document);

    public IReadOnlyList<Issue> CheckArithmetic(InvoiceDocument document, int currencyScale = 2) =>
        InvoiceArithmetic.Check(document, currencyScale);

    public Result Validate(byte[] xml, string ruleVersion) => rules.Validate(xml, ruleVersion, validator);

    /// <summary>Create an optional bounded streaming batch validator.</summary>
    public InvoiceBatchValidator CreateBatchValidator(BatchValidationOptions? options = null) => new(this, options);
}
