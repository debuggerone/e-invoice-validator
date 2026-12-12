// Validates Peppol billing documents using configured validation rules.

using EInvoice.Validation;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Validates the UBL Billing profile and process against an explicitly selected package version.</summary>
public sealed class PeppolBillingValidation
{
    private readonly ProfileRuleRegistry _rules;
    private readonly Validator _validator = new(new SaxonSchematron());
    private readonly string _version;

    public PeppolBillingValidation(string trustedRulePackageRoot) : this(trustedRulePackageRoot, "3.0.22") { }

    public PeppolBillingValidation(string trustedRulePackageRoot, string ruleVersion)
    {
        if (string.IsNullOrWhiteSpace(ruleVersion)) throw new ArgumentException("Rule version is required.", nameof(ruleVersion));
        _rules = PortableRulePackage.Load(trustedRulePackageRoot);
        _version = ruleVersion;
    }

    /// <summary>Returns the full diagnostics, including warnings; incomplete results fail closed.</summary>
    public Result Validate(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!PeppolBillingParticipantRules.Applies(message.Capability))
            throw new ArgumentException("Message does not use the supported UBL Billing 3.0 profile.", nameof(message));
        ValidateRouting(message);
        return _rules.Validate(message.Payload, _version, _validator);
    }

    internal static void ValidateRouting(Message message)
    {
        var identity = ProfileDetection.Detect(message.Payload);
        if (identity.Identity is null || identity.Identity.SpecificationId != "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0" ||
            identity.Identity.ProcessId != message.Capability.Process)
            throw new InvalidDataException("Billing document profile or process does not match the AS4 capability.");
        var documentType = identity.Identity.Syntax switch
        {
            InvoiceSyntax.UblInvoice => "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice",
            InvoiceSyntax.UblCreditNote => "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2::CreditNote",
            _ => null
        };
        if (documentType is null || message.Capability.DocumentType != documentType + "##" + identity.Identity.SpecificationId + "::2.1")
            throw new InvalidDataException("Billing document syntax does not match the AS4 capability.");
    }
}
