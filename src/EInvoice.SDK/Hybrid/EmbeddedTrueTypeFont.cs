// Reads embedded TrueType font data used in PDF generation.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace EInvoice.SDK.Hybrid;

// A deliberately restricted sfnt/TrueType reader. Only simple left-to-right BMP text is
// accepted; callers must use a shaping renderer for scripts needing layout or bidi processing.
internal sealed class EmbeddedTrueTypeFont
{
    private readonly Dictionary<string, (int Offset, int Length)> tables = new(StringComparer.Ordinal);
    private readonly Dictionary<char, (ushort Glyph, int Width)> used = new();
    private readonly int units, glyphCount, metricCount, cmap;
    public byte[] Bytes
    {
        get;
    }
    public int Ascent
    {
        get;
    }
    public int Descent
    {
        get;
    }
    public string BoundingBox
    {
        get;
    }

    public EmbeddedTrueTypeFont(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is < 128 or > 20_000_000)
            throw new ArgumentException("TrueType font exceeds the supported size bounds.");
        Bytes = (byte[])bytes.Clone();
        if (U32(0) != 0x00010000)
            throw new ArgumentException("Only standalone TrueType outline fonts are supported.");
        var count = U16(4);
        if (count is 0 or > 256)
            throw new ArgumentException("Invalid TrueType table directory.");
        for (var i = 0; i < count; i++)
        {
            var p = 12 + i * 16;
            var name = Encoding.ASCII.GetString(Slice(p, 4));
            var offset = checked((int)U32(p + 8));
            var length = checked((int)U32(p + 12));
            Slice(offset, length);
            if (!tables.TryAdd(name, (offset, length)))
                throw new ArgumentException("Duplicate TrueType table.");
        }
        var head = Table("head", 54);
        var hhea = Table("hhea", 36);
        var maxp = Table("maxp", 6);
        Table("glyf", 1);
        Table("loca", 2);
        Table("hmtx", 4);
        if (U32(head + 12) != 0x5F0F3CF5)
            throw new ArgumentException("Invalid TrueType header.");
        units = U16(head + 18);
        glyphCount = U16(maxp + 4);
        metricCount = U16(hhea + 34);
        if (units is < 16 or > 16384 || glyphCount == 0 || metricCount == 0 || metricCount > glyphCount)
            throw new ArgumentException("Invalid TrueType font metrics.");
        var os2 = Table("OS/2", 10);
        var rights = U16(os2 + 8);
        if ((rights & 0x0002) != 0 || (rights & 0x0200) != 0)
            throw new ArgumentException("TrueType embedding permissions do not permit outline embedding.");
        Ascent = Scale(I16(hhea + 4));
        Descent = Scale(I16(hhea + 6));
        BoundingBox = string.Join(" ", new[] { Scale(I16(head + 36)), Scale(I16(head + 38)), Scale(I16(head + 40)), Scale(I16(head + 42)) });
        var cmapTable = Table("cmap", 4);
        var entries = U16(cmapTable + 2);
        var selected = -1;
        var rank = -1;
        for (var i = 0; i < entries; i++)
        {
            var p = cmapTable + 4 + 8 * i;
            var platform = U16(p);
            var encoding = U16(p + 2);
            var sub = checked(cmapTable + (int)U32(p + 4));
            var format = U16(sub);
            var score = format == 12 && (platform == 0 || platform == 3 && encoding == 10) ? 2 :
                format == 4 && (platform == 0 || platform == 3 && encoding is 1 or 10) ? 1 : 0;
            if (score > rank && score > 0)
            {
                selected = sub;
                rank = score;
            }
        }
        if (selected < 0)
            throw new ArgumentException("TrueType font has no supported Unicode cmap.");
        cmap = selected;
    }

    public int Add(char character)
    {
        var category = char.GetUnicodeCategory(character);
        var supportedRange = character is >= '\u0020' and <= '\u02ff' or >= '\u0370' and <= '\u052f' or >= '\u1e00' and <= '\u1fff' or >= '\u2000' and <= '\u206f' or >= '\u20a0' and <= '\u20cf';
        if (!supportedRange || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.Surrogate)
            throw new ArgumentException($"Unsupported character U+{(int)character:X4}: bidirectional text, combining marks, complex scripts and supplementary characters require shaping.");
        if (used.TryGetValue(character, out var current))
            return current.Width;
        var glyph = Lookup(character);
        if (glyph == 0 || glyph >= glyphCount)
            throw new ArgumentException($"Font has no glyph for U+{(int)character:X4}.");
        var hmtx = Table("hmtx", checked(metricCount * 4));
        var width = Scale(U16(hmtx + Math.Min(glyph, metricCount - 1) * 4));
        if (width <= 0)
            throw new ArgumentException($"Font has no positive advance width for U+{(int)character:X4}.");
        used.Add(character, (glyph, width));
        return width;
    }

    public string Widths => string.Join(" ", used.OrderBy(x => x.Key).Select(x => $"{(int)x.Key} [{x.Value.Width}]"));
    public byte[] CidToGidMap
    {
        get
        {
            var result = new byte[(used.Count == 0 ? 1 : used.Keys.Max() + 1) * 2];
            foreach (var item in used)
                BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(item.Key * 2, 2), item.Value.Glyph);
            return result;
        }
    }
    public byte[] ToUnicode
    {
        get
        {
            var output = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /InvoiceUnicode def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            foreach (var group in used.Keys.OrderBy(x => x).Chunk(100))
            {
                output.Append(group.Length).Append(" beginbfchar\n");
                foreach (var c in group)
                    output.Append('<').Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append("> <").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append(">\n");
                output.Append("endbfchar\n");
            }
            output.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            return Encoding.ASCII.GetBytes(output.ToString());
        }
    }
    private ushort Lookup(char c)
    {
        if (U16(cmap) == 12)
        {
            var length = checked((int)U32(cmap + 4));
            Slice(cmap, length);
            var groups = U32(cmap + 12);
            if (groups > (length - 16) / 12)
                throw new ArgumentException("Invalid cmap groups.");
            for (var i = 0; i < groups; i++)
            {
                var p = checked(cmap + 16 + (int)i * 12);
                var start = U32(p);
                var end = U32(p + 4);
                if (c >= start && c <= end)
                    return checked((ushort)(U32(p + 8) + c - start));
            }
            return 0;
        }
        var size = U16(cmap + 2);
        Slice(cmap, size);
        var count = U16(cmap + 6) / 2;
        if (count == 0 || 16 + 8 * count > size)
            throw new ArgumentException("Invalid cmap segments.");
        var ends = cmap + 14;
        var starts = ends + count * 2 + 2;
        var deltas = starts + count * 2;
        var ranges = deltas + count * 2;
        for (var i = 0; i < count; i++)
        {
            if (c < U16(starts + i * 2) || c > U16(ends + i * 2))
                continue;
            var delta = I16(deltas + i * 2);
            var range = U16(ranges + i * 2);
            if (range == 0)
                return unchecked((ushort)(c + delta));
            var position = ranges + i * 2 + range + (c - U16(starts + i * 2)) * 2;
            if (position < cmap || position + 2 > cmap + size)
                throw new ArgumentException("Invalid cmap glyph offset.");
            var glyph = U16(position);
            return glyph == 0 ? (ushort)0 : unchecked((ushort)(glyph + delta));
        }
        return 0;
    }
    private int Scale(int value) => (int)Math.Round(value * 1000.0 / units, MidpointRounding.AwayFromZero);
    private int Table(string name, int min) => tables.TryGetValue(name, out var t) && t.Length >= min ? t.Offset : throw new ArgumentException("Missing or truncated TrueType table " + name + ".");
    private ReadOnlySpan<byte> Slice(int offset, int count) => offset < 0 || count < 0 || offset > Bytes.Length - count ? throw new ArgumentException("Truncated TrueType font.") : Bytes.AsSpan(offset, count);
    private ushort U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(Slice(offset, 2));
    private short I16(int offset) => BinaryPrimitives.ReadInt16BigEndian(Slice(offset, 2));
    private uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(Slice(offset, 4));
}
