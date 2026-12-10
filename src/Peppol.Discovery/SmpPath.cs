// Builds SMP service paths and SML DNS names from participant identifiers.

using Peppol.Core;
namespace Peppol.Discovery;

public static class SmpPath
{
    public const string ProductionSmlDomain = "participant.sml.prod.tech.peppol.org";
    public const string TestSmlDomain = "participant.sml.test.tech.peppol.org";

    public static string Build(Participant participant, string documentScheme, string documentId) =>
    Uri.EscapeDataString(participant.Scheme + "::" + participant.Value) + "/services/" + Uri.EscapeDataString(documentScheme + "::" + documentId);

    public static string Build(Participant participant, Capability capability) =>
     Build(participant, capability.DocumentTypeScheme, capability.DocumentType);

    public static string BuildServiceGroup(Participant participant) =>
     Uri.EscapeDataString(PeppolIdentifiers.ParticipantId(participant));

    public static string BuildSmlDnsName(Participant participant, string smlDomain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(smlDomain);
        var domain = smlDomain.Trim().TrimEnd('.');
        if (domain.Length == 0 || domain.Split('.').Any(label => label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' || label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
            throw new ArgumentException("The SML domain must be a valid DNS name.", nameof(smlDomain));
        PeppolIdentifiers.ValidateDnsLabel(participant.Scheme, nameof(participant));
        var scheme = participant.Scheme.ToLowerInvariant();
        return PeppolIdentifiers.SmlParticipantLabel(participant).ToLowerInvariant() + "." + scheme + "." + domain.ToLowerInvariant();
    }
}
