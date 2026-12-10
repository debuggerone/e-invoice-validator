// Checks Peppol identifiers, discovery paths and related client behavior.

using Peppol.Core;
using Peppol.Discovery;

namespace SmokeCases.Peppol;

internal static class Cases
{
    public static int Run(Action<bool, string> check)
    {
        var participant = new Participant("iso6523-actorid-upis", "0010:5798000000001");
        var capability = new Capability("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0::2.1",
            "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0");
        check(PeppolIdentifiers.ParticipantId(participant) == "iso6523-actorid-upis::0010:5798000000001", "Canonical participant identifier");
        check(PeppolIdentifiers.DocumentTypeId(capability).StartsWith("busdox-docid-qns::", StringComparison.Ordinal), "Default document type scheme");
        check(PeppolIdentifiers.ProcessId(capability).StartsWith("cenbii-procid-ubl::", StringComparison.Ordinal), "Default process scheme");
        check(PeppolIdentifiers.SmlParticipantLabel(participant) == "XUKHFQABQZIKI3YKVR2FHR4SNFA3PF5VPQ6K4TONV3LMVSY5ARVQ", "SML lowercase SHA-256 and Base32 label");
        check(SmpPath.BuildSmlDnsName(participant, SmpPath.ProductionSmlDomain) ==
            "xukhfqabqziki3ykvr2fhr4snfa3pf5vpq6k4tonv3lmvsy5arvq.iso6523-actorid-upis.participant.sml.prod.tech.peppol.org",
            "SML DNS name uses configured production zone");
        check(SmpPath.Build(participant, capability).StartsWith("iso6523-actorid-upis%3A%3A0010%3A5798000000001/services/", StringComparison.Ordinal),
            "SMP service metadata path encoding");
        check(SmpPath.BuildServiceGroup(participant).Contains("%3A%3A", StringComparison.Ordinal), "SMP service group path encoding");
        var rejected = false;
        try
        {
            _ = SmpPath.BuildSmlDnsName(new Participant("bad/scheme", "123"), SmpPath.TestSmlDomain);
        }
        catch (ArgumentException) { rejected = true; }
        check(rejected, "SML DNS name rejects invalid scheme labels");
        return 8;
    }
}
