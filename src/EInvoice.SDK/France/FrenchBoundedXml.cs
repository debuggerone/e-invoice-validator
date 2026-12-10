// Reads bounded, non-networked XML snapshots for French supplemental checks.

using System.Xml;
using System.Xml.Linq;
using System.Text;

namespace EInvoice.SDK.France;

internal static class FrenchBoundedXml
{
    internal static bool ExceedsCharacterLimit(string value, int limit)
    {
        var count = 0;
        foreach (var rune in value.EnumerateRunes())
            if (++count > limit) return true;
        return false;
    }

    internal static XElement Load(byte[] xml)
    {
        if (xml.Length > 40_000_000) throw new InvalidDataException("XML input exceeds the byte limit.");
        var snapshot = (byte[])xml.Clone();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20_000_000 };
        using (var stream = new MemoryStream(snapshot, writable: false))
        using (var reader = XmlReader.Create(stream, settings))
        {
            var nodes = 0;
            while (reader.Read())
            {
                nodes += 1 + reader.AttributeCount;
                if (nodes > 500_000 || reader.Depth > 128)
                    throw new InvalidDataException("XML structure exceeds the limit.");
            }
        }
        using var input = new MemoryStream(snapshot, writable: false);
        using var bounded = XmlReader.Create(input, settings);
        return XDocument.Load(bounded, LoadOptions.SetLineInfo).Root ?? throw new InvalidDataException("Missing XML document root.");
    }
}
