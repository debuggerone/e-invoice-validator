// Reads bounded, non-networked XML snapshots for French supplemental checks.

using System.Xml;
using System.Xml.Linq;
using System.Text;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchBoundedXml
{
    private static readonly AsyncLocal<XmlInputLimits?> CurrentLimits = new();
    internal static XmlInputLimits Limits => CurrentLimits.Value ?? new XmlInputLimits();

    internal static IDisposable UseLimits(XmlInputLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.MaxBytes is < 1 or > XmlInputLimits.HardMaxBytes || limits.MaxCharacters is < 1 or > XmlInputLimits.HardMaxBytes ||
            limits.MaxNodes is < 1 or > XmlInputLimits.HardMaxNodes || limits.MaxDepth is < 1 or > XmlInputLimits.HardMaxDepth)
            throw new ArgumentOutOfRangeException(nameof(limits));
        var previous = CurrentLimits.Value;
        CurrentLimits.Value = limits;
        return new Scope(previous);
    }

    private sealed class Scope(XmlInputLimits? previous) : IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            CurrentLimits.Value = previous;
            disposed = true;
        }
    }
    internal static bool ExceedsCharacterLimit(string value, int limit)
    {
        var count = 0;
        foreach (var rune in value.EnumerateRunes())
            if (++count > limit) return true;
        return false;
    }

    internal static XElement Load(byte[] xml)
    {
        if (xml.Length > Limits.MaxBytes) throw new InvalidDataException("XML input exceeds the byte limit.");
        var snapshot = (byte[])xml.Clone();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Limits.MaxCharacters };
        using (var stream = new MemoryStream(snapshot, writable: false))
        using (var reader = XmlReader.Create(stream, settings))
        {
            var nodes = 0;
            while (reader.Read())
            {
                nodes += 1 + reader.AttributeCount;
                if (nodes > Limits.MaxNodes || reader.Depth > Limits.MaxDepth)
                    throw new InvalidDataException("XML structure exceeds the limit.");
            }
        }
        using var input = new MemoryStream(snapshot, writable: false);
        using var bounded = XmlReader.Create(input, settings);
        return XDocument.Load(bounded, LoadOptions.SetLineInfo).Root ?? throw new InvalidDataException("Missing XML document root.");
    }
}
