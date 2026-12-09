using EInvoice.SDK.Invoices;
using EInvoice.SDK.Batch;
using EInvoice.Validation;

namespace EInvoice.SDK;

/// <summary>Public entry point for parsing, serialization, conversion and rule-package validation.</summary>
public sealed class EInvoiceSdk
{
    private readonly ProfileRuleRegistry rules;
    private readonly Validator validator;

    public EInvoiceSdk(ProfileRuleRegistry rules, Validator? validator = null)
    {
        this.rules = rules ?? throw new ArgumentNullException(nameof(rules));
        this.validator = validator ?? new Validator(new SaxonSchematron());
    }

    public static EInvoiceSdk FromRulePackage(string trustedPackageRoot) =>
        new(PortableRulePackage.Load(trustedPackageRoot));

    /// <summary>Precompile all verified stylesheets in the registered rule packages.</summary>
    public void Prewarm() => rules.Prewarm(new SaxonSchematron());

    public InvoiceReadResult Read(byte[] xml) => InvoiceXml.Read(xml);

    public byte[] Write(InvoiceDocument document) => InvoiceXml.Write(document);

    public InvoiceConversionResult Convert(byte[] xml, InvoiceSyntax targetSyntax, bool allowLossy = false) =>
        InvoiceConverter.Convert(xml, targetSyntax, allowLossy);

    public IReadOnlyList<Issue> CheckArithmetic(InvoiceDocument document, int currencyScale = 2) =>
        InvoiceArithmetic.Check(document, currencyScale);

    public Result Validate(byte[] xml, string ruleVersion) => rules.Validate(xml, ruleVersion, validator);

    /// <summary>Create an optional bounded streaming batch validator.</summary>
    public InvoiceBatchValidator CreateBatchValidator(BatchValidationOptions? options = null) => new(this, options);
}
