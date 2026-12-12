using EInvoice.Validation;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Validates an XRechnung UBL payload against an explicitly selected rule package.</summary>
public sealed class PeppolXRechnungValidation
{
    private const string Profile = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
    private const string InvoiceCapability = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##" + Profile + "::2.1";
    private const string CreditCapability = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2::CreditNote##" + Profile + "::2.1";
    private readonly ProfileRuleRegistry rules;
    private readonly Validator validator = new(new SaxonSchematron());
    private readonly string version;

    public PeppolXRechnungValidation(string trustedRulePackageRoot, string ruleVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleVersion);
        var package = PortableRulePackage.LoadWithIdentity(trustedRulePackageRoot);
        if (package.Standard != "xrechnung" || package.Version != ruleVersion)
            throw new InvalidDataException("Expected the selected XRechnung rule package and version.");
        rules = package.Registry;
        version = ruleVersion;
    }

    /// <summary>Identifies the exact XRechnung UBL invoice and credit-note capability family.</summary>
    public static bool Applies(Capability capability) => capability.DocumentType is InvoiceCapability or CreditCapability;

    public Result Validate(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Applies(message.Capability)) throw new ArgumentException("Unsupported XRechnung capability.", nameof(message));
        var identity = ProfileDetection.Detect(message.Payload).Identity;
        var expected = message.Capability.DocumentType.StartsWith("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::", StringComparison.Ordinal)
            ? InvoiceSyntax.UblInvoice : InvoiceSyntax.UblCreditNote;
        if (identity is null || identity.Syntax != expected || identity.SpecificationId != Profile || identity.ProcessId != message.Capability.Process)
            throw new InvalidDataException("XRechnung syntax, profile or process does not match the AS4 capability.");
        return rules.Validate(message.Payload, version, validator);
    }
}
