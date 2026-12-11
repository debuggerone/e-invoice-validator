using System.Globalization;
using System.Text;
using EInvoice.Validation;
using indice.Edi;
using static EInvoice.SDK.Edifact.EdifactInvoic;

namespace EInvoice.SDK.Edifact;

/// <summary>Syntax characters used by an interchange; values remain decoded strings.</summary>
public sealed record EdifactSeparators(char Component, char Element, char Decimal, char Release, char Terminator, bool HasAdvice);
public sealed record EdifactSegment(string Tag, IReadOnlyList<IReadOnlyList<string>> Elements);
public sealed record EdifactMessage(string MessageType, EdifactEnvelope Envelope, EdifactSeparators Separators, IReadOnlyList<EdifactSegment> Segments);
public sealed record EdifactMessageReadResult(EdifactMessage? Message, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Message is not null && Issues.Count == 0;
}

/// <summary>Bounded, generic segment-level access for one INVOIC or ORDERS message.</summary>
public static class EdifactRaw
{
    public static EdifactMessageReadResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var scanned = Tokenize(data);
            var segments = scanned.Segments;
            var cursor = new Cursor(scanned);
            // Additional envelope components remain available in Segments and are not interpreted here.
            var unb = cursor.Take("UNB");
            unb.Expect(1, 0, "UNOC"); unb.Expect(1, 1, "3");
            var date = unb.Required(4, 0); var time = unb.Required(4, 1);
            if (date.Length != 6 || time.Length != 4 || !int.TryParse(date.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
                !DateTime.TryParseExact((year >= 50 ? "19" : "20") + date + time, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var prepared))
                throw new FormatException("Invalid UNB preparation date or time.");
            var unh = cursor.Take("UNH");
            var type = unh.Required(2, 0);
            if (type is not ("INVOIC" or "ORDERS")) throw new FormatException("Only INVOIC and ORDERS messages are supported.");
            unh.Expect(2, 1, "D"); unh.Expect(2, 3, "UN");
            var version = unh.Required(2, 2) switch { "96A" => EdifactDirectory.D96A, "22A" => EdifactDirectory.D22A, "01B" => EdifactDirectory.D01B, _ => throw new FormatException("Unsupported directory.") };
            string? association = null;
            if (version == EdifactDirectory.D01B)
            {
                association = unh.Required(2, 4);
                if (association != "EAN010") throw new FormatException("Unsupported D01B association code.");
            }
            var messageRef = unh.Required(1, 0); var interchangeRef = unb.Required(5, 0);
            if (segments.Count < 4 || segments[^2].Tag != "UNT" || segments[^1].Tag != "UNZ") throw new FormatException("Expected UNT and UNZ trailers.");
            if (segments.Skip(2).Take(segments.Count - 4).Any(s => s.Tag is "UNB" or "UNH" or "UNT" or "UNZ" or "UNG" or "UNE"))
                throw new FormatException("Nested, grouped or multiple messages are not supported.");
            var unt = segments[^2]; unt.Shape((1, 0), (2, 0)); unt.Expect(2, 0, messageRef);
            if (!int.TryParse(unt.Required(1, 0), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count != segments.Count - 2)
                throw new FormatException("UNT segment count does not match the message.");
            var unz = segments[^1]; unz.Shape((1, 0), (2, 0)); unz.Expect(1, 0, "1"); unz.Expect(2, 0, interchangeRef);
            var advice = data.Length >= 9 && data[0] == 'U' && data[1] == 'N' && data[2] == 'A';
            var separators = advice ? new EdifactSeparators((char)data[3], (char)data[4], (char)data[5], (char)data[6], (char)data[8], true)
                : new EdifactSeparators(':', '+', '.', '?', '\'', false);
            var envelope = new EdifactEnvelope(unb.Required(2, 0), unb.Required(3, 0), prepared, interchangeRef, messageRef, version)
            {
                AssociationCode = association,
                SenderQualifier = version == EdifactDirectory.D01B ? unb.Optional(2, 1) : null,
                RecipientQualifier = version == EdifactDirectory.D01B ? unb.Optional(3, 1) : null,
                SenderRoutingAddress = version == EdifactDirectory.D01B ? unb.Optional(2, 2) : null,
                RecipientRoutingAddress = version == EdifactDirectory.D01B ? unb.Optional(3, 2) : null,
                ApplicationReference = version == EdifactDirectory.D01B ? unb.Optional(7, 0) : null,
                ProcessingPriority = version == EdifactDirectory.D01B ? unb.Optional(8, 0) : null,
                AcknowledgementRequest = version == EdifactDirectory.D01B ? unb.Optional(9, 0) : null,
                CommunicationsAgreement = version == EdifactDirectory.D01B ? unb.Optional(10, 0) : null,
                TestIndicator = version == EdifactDirectory.D01B ? unb.Optional(11, 0) : null,
                CommonAccessReference = version == EdifactDirectory.D01B ? unh.Optional(3, 0) : null,
                TransferSequence = version == EdifactDirectory.D01B ? unh.Optional(4, 0) : null,
                TransferIndicator = version == EdifactDirectory.D01B ? unh.Optional(4, 1) : null
            };
            var raw = segments.Select(s => new EdifactSegment(s.Tag, s.Values.Skip(1).Select(e => (IReadOnlyList<string>)e.ToArray()).ToArray())).ToArray();
            return new(new EdifactMessage(type, envelope, separators, raw), Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return new(null, [new Issue("edifact", "error", ex.Message)]);
        }
    }

    public static EdifactWriteResult Write(EdifactMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        try
        {
            if (message.Envelope is null) throw new FormatException("Message envelope is required.");
            var syntax = message.Separators ?? throw new FormatException("Service characters are required.");
            var chars = new[] { syntax.Component, syntax.Element, syntax.Decimal, syntax.Release, syntax.Terminator };
            if (chars.Distinct().Count() != 5 || chars.Any(c => c <= ' ' || c > '~') || syntax.Decimal is not ('.' or ',')) throw new FormatException("Invalid service characters.");
            if (!syntax.HasAdvice && syntax != new EdifactSeparators(':', '+', '.', '?', '\'', false)) throw new FormatException("Non-default service characters require UNA.");
            if (message.Segments is null || message.Segments.Count > 20_000) throw new FormatException("Invalid segment collection.");
            var output = new StringBuilder(); var grammar = new EdiGrammar();
            grammar.SetAdvice(syntax.Element, syntax.Element, syntax.Component, syntax.Terminator, syntax.Release, ' ', syntax.Decimal);
            using (var writer = new EdiTextWriter(new StringWriter(output, CultureInfo.InvariantCulture), grammar))
            {
                if (syntax.HasAdvice) writer.WriteServiceStringAdvice();
                foreach (var segment in message.Segments)
                {
                    if (segment is null || segment.Tag is not { Length: 3 } || !segment.Tag.All(c => c is >= 'A' and <= 'Z') || segment.Elements is null || segment.Elements.Count > 49)
                        throw new FormatException("Invalid segment.");
                    writer.WriteSegmentName(segment.Tag);
                    for (var i = 0; i < segment.Elements.Count; i++)
                    {
                        if (i > 0) writer.WriteToken(EdiToken.ElementStart);
                        var element = segment.Elements[i];
                        if (element is null || element.Count is 0 or > 20) throw new FormatException("Invalid element.");
                        foreach (var component in element)
                        {
                            if (component is null || component.Length > 4096 || component.Any(c => c < ' ' || c > '\u00ff' || c is >= '\u007f' and < '\u00a0'))
                                throw new FormatException("Invalid component.");
                            if (component.Length == 0) writer.WriteNull(); else writer.WriteValue(component);
                        }
                    }
                    if (output.Length > 2_000_000) throw new FormatException("Interchange exceeds the size limit.");
                }
            }
            if (output.Length > 2_000_000) throw new FormatException("Interchange exceeds the size limit.");
            var bytes = Encoding.Latin1.GetBytes(output.ToString());
            var replay = Read(bytes);
            if (!replay.Succeeded) throw new FormatException("Generated interchange failed its envelope checks.");
            var replayMessage = replay.Message!;
            var actualEnvelope = replayMessage.Envelope;
            // Older raw JSON did not expose these optional fields; its segment values remain authoritative.
            if (message.Envelope.Directory == EdifactDirectory.D01B && !HasExtendedEnvelope(message.Envelope))
                actualEnvelope = actualEnvelope with { SenderRoutingAddress = null, RecipientRoutingAddress = null, ApplicationReference = null, ProcessingPriority = null,
                    AcknowledgementRequest = null, CommunicationsAgreement = null, TestIndicator = null, CommonAccessReference = null, TransferSequence = null, TransferIndicator = null };
            if (replayMessage.MessageType != message.MessageType || actualEnvelope != message.Envelope || replayMessage.Separators != message.Separators)
                throw new FormatException("Message metadata does not match its envelope segments.");
            if (message.Segments.Count != replayMessage.Segments.Count) throw new FormatException("Generated interchange changed segment count.");
            for (var i = 0; i < message.Segments.Count; i++)
            {
                var before = message.Segments[i]; var after = replayMessage.Segments[i];
                if (before.Tag != after.Tag || before.Elements.Count != after.Elements.Count) throw new FormatException("Generated interchange changed segment structure.");
                for (var e = 0; e < before.Elements.Count; e++)
                    if (!before.Elements[e].SequenceEqual(after.Elements[e], StringComparer.Ordinal))
                        throw new FormatException("Generated interchange changed element structure or values.");
            }
            return new(bytes, ["/interchange/formatting (segment line breaks may be normalized)"], Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or EdiException)
        {
            return new(null, Array.Empty<string>(), [new Issue("edifact", "error", ex.Message)]);
        }
    }

    internal static bool HasExtendedEnvelope(EdifactEnvelope envelope) =>
        envelope.SenderRoutingAddress is not null || envelope.RecipientRoutingAddress is not null || envelope.ApplicationReference is not null ||
        envelope.ProcessingPriority is not null || envelope.AcknowledgementRequest is not null || envelope.CommunicationsAgreement is not null ||
        envelope.TestIndicator is not null || envelope.CommonAccessReference is not null || envelope.TransferSequence is not null || envelope.TransferIndicator is not null;
}
