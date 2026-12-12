using EInvoice.Validation;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Validates the distinct Peppol BIS Self-Billing rule package.</summary>
public sealed class PeppolSelfBillingValidation
{
    private readonly ProfileRuleRegistry _rules;
    private readonly Validator _validator = new(new SaxonSchematron());
    private readonly string _version;

    public PeppolSelfBillingValidation(string trustedRulePackageRoot, string ruleVersion = "3.0.2")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleVersion);
        var package = PortableRulePackage.LoadWithIdentity(trustedRulePackageRoot);
        if (package.Standard != "peppol-self-billing" || package.Version != ruleVersion)
            throw new InvalidDataException("Expected the selected Self-Billing rule package and version.");
        _rules = package.Registry;
        _version = ruleVersion;
    }

    public Result Validate(Message message)
    {
        PeppolSelfBillingProfile.ValidateRouting(message);
        var identity = ProfileDetection.Detect(message.Payload).Identity;
        if (identity is null || identity.SpecificationId != PeppolSelfBillingProfile.SpecificationId || identity.ProcessId != PeppolSelfBillingProfile.ProcessId ||
            identity.Syntax != (message.Capability.DocumentType == PeppolSelfBillingProfile.InvoiceDocumentType ? InvoiceSyntax.UblInvoice : InvoiceSyntax.UblCreditNote))
            throw new InvalidDataException("Self-billing document identity does not match the AS4 capability.");
        return _rules.Validate(message.Payload, _version, _validator);
    }
}
