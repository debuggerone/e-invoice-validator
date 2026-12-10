// Classifies transactions using configured participant and provider information.

using System.Text.Json;
using Peppol.Core;

namespace Peppol.Client;

/// <summary>Trusted directory entry for a participant and its service provider and end-user identity.</summary>
public sealed record StatisticsParticipant(string Scheme, string Identifier, string ProviderId, string Country, string? EndUserKey);

/// <summary>
/// Classifies transport events using an operator-controlled snapshot of participant,
/// country, provider and stable end-user mappings. Entries must be kept synchronized
/// with actual authenticated network relationships; this class does not infer them.
/// </summary>
public sealed class ConfiguredPeppolStatisticsClassifier : IPeppolStatisticsClassifier
{
    private readonly Dictionary<string, StatisticsParticipant> _participants;
    private readonly string _localProviderId;
    private readonly Func<DateTimeOffset> _clock;
    private readonly OpenPeppolCodeLists _lists;

    public ConfiguredPeppolStatisticsClassifier(string localProviderId, IEnumerable<StatisticsParticipant> participants, OpenPeppolCodeLists lists,
        Func<DateTimeOffset>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(localProviderId) || localProviderId.Any(char.IsControl))
            throw new ArgumentException("Invalid local provider identity.", nameof(localProviderId));
        ArgumentNullException.ThrowIfNull(participants);
        _localProviderId = localProviderId;
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _participants = new Dictionary<string, StatisticsParticipant>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in participants)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var participant = new Participant(entry.Scheme, entry.Identifier);
            var key = PeppolIdentifiers.ParticipantId(participant);
            if (string.IsNullOrWhiteSpace(entry.ProviderId) || entry.ProviderId.Any(char.IsControl) ||
                !PeppolReportingCountries.Transaction(entry.Country) ||
                entry.EndUserKey is not null && (string.IsNullOrWhiteSpace(entry.EndUserKey) || entry.EndUserKey.Any(char.IsControl)))
                throw new ArgumentException("Invalid reporting participant mapping.", nameof(participants));
            if (!_participants.TryAdd(key, entry))
                throw new ArgumentException("Duplicate participant mapping.", nameof(participants));
        }
        if (_participants.Count == 0)
            throw new ArgumentException("At least one participant mapping is required.", nameof(participants));
    }

    public static ConfiguredPeppolStatisticsClassifier Load(string path, string localProviderId, string codeListDirectory)
    {
        var file = new FileInfo(path);
        if (file.Length is <= 0 or > 4_000_000)
            throw new InvalidDataException("Invalid statistics directory size.");
        using var stream = file.OpenRead();
        var entries = JsonSerializer.Deserialize<StatisticsParticipant[]>(stream)
            ?? throw new InvalidDataException("Invalid statistics directory.");
        return new ConfiguredPeppolStatisticsClassifier(localProviderId, entries, OpenPeppolCodeLists.Load(codeListDirectory));
    }

    public Task<StatisticsClassification> ClassifyAsync(Message message, PeppolTransactionDirection direction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
        var sender = Find(message.Sender);
        if (message.SenderCountry is { } country && sender.Country != country)
            throw new InvalidDataException("Authenticated SBDH sender country differs from the reporting directory.");
        var receiver = Find(message.Receiver);
        var local = direction == PeppolTransactionDirection.Outgoing ? sender : receiver;
        var remote = direction == PeppolTransactionDirection.Outgoing ? receiver : sender;
        if (!string.Equals(local.ProviderId, _localProviderId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(local.EndUserKey) ||
            !PeppolReportingCountries.EndUser(local.Country))
            throw new InvalidDataException("Local participant is not mapped to this provider and a stable end user.");
        var now = _clock();
        if (now == default)
            throw new InvalidOperationException("Invalid statistics clock.");
        var date = DateOnly.FromDateTime(now.UtcDateTime);
        var capability = message.Capability ?? throw new ArgumentException("Missing capability.", nameof(message));
        _lists.Participants.Validate(message.Sender);
        _lists.Participants.Validate(message.Receiver);
        _lists.Capabilities.Validate(capability);
        _ = PeppolIdentifiers.DocumentTypeId(capability);
        _ = PeppolIdentifiers.ProcessId(capability);
        var transaction = new AcknowledgedPeppolTransaction(message.Id, date, direction, remote.ProviderId,
            VerifiedSmpMetadata.As4Profile, capability.DocumentTypeScheme, capability.DocumentType,
            capability.ProcessScheme, capability.Process, sender.Country, receiver.Country);
        var endUser = new PeppolEndUserActivity(local.EndUserKey!, date, direction, local.Country,
            capability.DocumentTypeScheme, capability.DocumentType, capability.ProcessScheme, capability.Process);
        return Task.FromResult(new StatisticsClassification(transaction, [endUser]));
    }

    public string ResolveSenderCountry(Participant sender) => Find(sender).Country;

    private StatisticsParticipant Find(Participant participant) =>
        _participants.TryGetValue(PeppolIdentifiers.ParticipantId(participant), out var entry)
            ? entry : throw new InvalidDataException("Reporting participant mapping is missing.");
}
