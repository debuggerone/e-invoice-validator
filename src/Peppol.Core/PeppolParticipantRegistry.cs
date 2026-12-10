// Loads and checks Peppol participant identifier schemes.

using System.Text;

namespace Peppol.Core;

/// <summary>
/// Validates the ISO 6523 participant meta-scheme against an explicitly supplied
/// participant scheme registry. Callers must provision the correct current
/// OpenPeppol list and its registerability rules for their network environment.
/// </summary>
public sealed class PeppolParticipantRegistry
{
    private readonly HashSet<string> _allowedSchemes;
    private readonly bool _validatePublishedFormats;

    public PeppolParticipantRegistry(IEnumerable<string> registerableSchemes, bool validatePublishedFormats = false)
    {
        ArgumentNullException.ThrowIfNull(registerableSchemes);
        _allowedSchemes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scheme in registerableSchemes)
        {
            if (!ValidScheme(scheme))
                throw new ArgumentException("Each participant scheme must contain four ASCII digits.", nameof(registerableSchemes));
            _allowedSchemes.Add(scheme);
        }
        if (_allowedSchemes.Count == 0)
            throw new ArgumentException("At least one registerable scheme is required.", nameof(registerableSchemes));
        _validatePublishedFormats = validatePublishedFormats;
    }

    public void Validate(Participant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        _ = PeppolIdentifiers.ParticipantId(participant);
        if (!string.Equals(participant.Scheme, "iso6523-actorid-upis", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Unsupported participant meta-scheme.", nameof(participant));
        var separator = participant.Value.IndexOf(':');
        if (separator != 4 || !ValidScheme(participant.Value[..separator]) || !_allowedSchemes.Contains(participant.Value[..separator]))
            throw new ArgumentException("Participant scheme is not registered for this environment.", nameof(participant));
        var value = participant.Value[(separator + 1)..];
        if (string.IsNullOrWhiteSpace(value) || value.EnumerateRunes().Count() > 130 || value.Any(char.IsControl))
            throw new ArgumentException("Invalid participant identifier value.", nameof(participant));
        if (_validatePublishedFormats)
            PeppolSchemeFormats.Validate(participant.Value[..separator], value);
    }

    private static bool ValidScheme(string? value) => value is { Length: 4 } && value.All(char.IsAsciiDigit);
}
