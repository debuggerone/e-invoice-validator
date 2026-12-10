// Validates Peppol billing documents using configured validation rules.

using EInvoice.Validation;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Validates exact UBL Billing 3.0 profile and process against the explicit 3.0.22 package.</summary>
public sealed class PeppolBillingValidation
{
    private readonly ProfileRuleRegistry _rules;
    private readonly Validator _validator = new(new SaxonSchematron());

    public PeppolBillingValidation(string trustedRulePackageRoot) => _rules = PortableRulePackage.Load(trustedRulePackageRoot);

    /// <summary>Returns the full diagnostics, including warnings; incomplete results fail closed.</summary>
    public Result Validate(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!PeppolBillingParticipantRules.Applies(message.Capability))
            throw new ArgumentException("Message does not use the supported UBL Billing 3.0 profile.", nameof(message));
        var identity = ProfileDetection.Detect(message.Payload);
        if (identity.Identity is null || identity.Identity.SpecificationId != "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0" ||
            identity.Identity.ProcessId != message.Capability.Process)
            throw new InvalidDataException("Billing document profile or process does not match the AS4 capability.");
        return _rules.Validate(message.Payload, "3.0.22", _validator);
    }
}
