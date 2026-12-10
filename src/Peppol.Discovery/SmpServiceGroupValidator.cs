// Validates SMP service group documents before publication.

using System.Xml;
using System.Xml.Linq;
using Peppol.Core;

namespace Peppol.Discovery;

/// <summary>Validates participant binding and same-SMP service references before publication.</summary>
public sealed class SmpServiceGroupValidator : ISmpServiceGroupValidator
{
    private static readonly XNamespace Smp = "http://busdox.org/serviceMetadata/publishing/1.0/";
    private static readonly XNamespace Ids = "http://busdox.org/transport/identifiers/1.0/";
    private readonly Uri _baseUri;

    public SmpServiceGroupValidator(Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri || baseUri.Scheme != Uri.UriSchemeHttps || baseUri.Port != 443 ||
            !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
            throw new ArgumentException("Invalid SMP base URI.", nameof(baseUri));
        _baseUri = baseUri;
    }

    public void Validate(ReadOnlyMemory<byte> serviceGroup, Participant participant)
    {
        _ = PeppolIdentifiers.ParticipantId(participant);
        if (serviceGroup.IsEmpty || serviceGroup.Length > 1024 * 1024)
            throw new InvalidDataException("Invalid service group size.");
        using var source = new MemoryStream(serviceGroup.ToArray(), writable: false);
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1024 * 1024
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Smp + "ServiceGroup")
            throw new InvalidDataException("Invalid SMP service group root.");
        var identifiers = root.Elements(Ids + "ParticipantIdentifier").Take(2).ToArray();
        if (identifiers.Length != 1 || !string.Equals((string?)identifiers[0].Attribute("scheme"), participant.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(identifiers[0].Value, participant.Value, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Service group participant mismatch.");
        var collections = root.Elements(Smp + "ServiceMetadataReferenceCollection").Take(2).ToArray();
        if (collections.Length != 1)
            throw new InvalidDataException("Missing or ambiguous SMP reference collection.");
        var expectedPrefix = _baseUri.AbsoluteUri.TrimEnd('/') + "/" + SmpPath.BuildServiceGroup(participant) + "/services/";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in collections[0].Elements(Smp + "ServiceMetadataReference"))
        {
            var href = (string?)reference.Attribute("href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(href, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                !uri.AbsoluteUri.StartsWith(expectedPrefix, StringComparison.Ordinal) || !seen.Add(uri.AbsoluteUri))
                throw new InvalidDataException("Invalid or duplicate SMP service reference.");
        }
    }
}
