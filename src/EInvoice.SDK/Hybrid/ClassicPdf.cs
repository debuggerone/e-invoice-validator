// Strict single-revision PDF 1.7 subset. Resolve objects by xref, never by scanning payload bytes.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EInvoice.SDK.Hybrid;

internal sealed class ClassicPdf
{
    internal sealed record Entry(string Dictionary, ReadOnlyMemory<byte>? Stream = null);
    private const string Header = "%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n";
    private readonly List<Entry> objects = [new("")];
    internal int Count => objects.Count;
    internal Entry this[int number] { get => objects[number]; set => objects[number] = value; }
    internal void Add(Entry entry) => objects.Add(entry);

    private ClassicPdf() { }

    internal static ClassicPdf Parse(byte[] bytes, HybridPdfLimits limits)
    {
        if (limits.MaxAttachments < 1 || limits.MaxIndexBytes < 1 || limits.MaxAttachmentBytes < 1 ||
            limits.MaxTotalAttachmentBytes < 1 || bytes.Length > limits.MaxPdfBytes ||
            !bytes.AsSpan().StartsWith(Encoding.Latin1.GetBytes(Header)))
            throw new InvalidDataException("Invalid limits or unsupported PDF header.");

        var tail = Encoding.ASCII.GetString(bytes.AsSpan(Math.Max(0, bytes.Length - 256)));
        var trailer = Regex.Match(tail, @"trailer\n<< /Size ([0-9]{1,5}) /Root 1 0 R /ID \[<[0-9A-Fa-f]{32}><[0-9A-Fa-f]{32}>\] >>\nstartxref\n([0-9]{1,10})\n%%EOF\n\z", RegexOptions.CultureInvariant);
        if (!trailer.Success || !int.TryParse(trailer.Groups[2].Value, CultureInfo.InvariantCulture, out var xref))
            throw new InvalidDataException("Expected a complete single-revision trailer.");
        int count = int.Parse(trailer.Groups[1].Value, CultureInfo.InvariantCulture);
        var prefix = $"xref\n0 {count}\n0000000000 65535 f \n";
        if (count is < 8 or > 4096 || xref < Header.Length ||
            (long)xref + prefix.Length + (count - 1) * 20 + trailer.Length != bytes.Length ||
            !bytes.AsSpan(xref).StartsWith(Encoding.ASCII.GetBytes(prefix)))
            throw new InvalidDataException("Invalid classic cross-reference table.");

        var remaining = limits.MaxIndexBytes - (bytes.Length - xref);
        var offsets = new int[count + 1];
        offsets[count] = xref;
        for (var i = 1; i < count; i++)
        {
            var row = bytes.AsSpan(xref + prefix.Length + (i - 1) * 20, 20);
            if (!row[10..].SequenceEqual(" 00000 n \n"u8) ||
                !int.TryParse(row[..10], NumberStyles.None, CultureInfo.InvariantCulture, out offsets[i]) ||
                offsets[i] <= offsets[i - 1] || offsets[i] >= xref || (i == 1 && offsets[i] != Header.Length))
                throw new InvalidDataException("Unsupported object offset or generation.");
        }

        var pdf = new ClassicPdf();
        for (var i = 1; i < count; i++)
        {
            var block = bytes.AsMemory(offsets[i], offsets[i + 1] - offsets[i]);
            var label = Encoding.ASCII.GetBytes($"{i} 0 obj\n");
            if (!block.Span.StartsWith(label) || !block.Span.EndsWith("\nendobj\n"u8) || block.Length <= label.Length + 8)
                throw new InvalidDataException("Object boundary mismatch.");
            var value = block[label.Length..^8];
            int newline = value.Span.IndexOf((byte)'\n');
            var line = value.Span[..(newline < 0 ? value.Length : newline)];
            remaining -= line.Length;
            if (remaining < 0 || !line.StartsWith("<< "u8) || !line.EndsWith(" >>"u8) ||
                line.ContainsAnyExceptInRange((byte)32, (byte)126) || line.IndexOf("endobj"u8) >= 0)
                throw new InvalidDataException("Unsupported or oversized object dictionary.");
            string dictionary = Encoding.ASCII.GetString(line);
            if (newline < 0)
            {
                pdf.Add(new(dictionary));
                continue;
            }
            var content = value[(newline + 1)..];
            if (content.Length < 17 || !content.Span.StartsWith("stream\n"u8) || !content.Span.EndsWith("\nendstream"u8))
                throw new InvalidDataException("Invalid stream framing.");
            var data = content[7..^10];
            string suffix = $" /Length {data.Length} >>";
            if (!dictionary.EndsWith(suffix, StringComparison.Ordinal))
                throw new InvalidDataException("Stream length mismatch.");
            pdf.Add(new(dictionary[3..^suffix.Length], data));
        }
        return pdf;
    }

    internal byte[] Serialize(int limit)
    {
        using var output = new MemoryStream();
        void Append(ReadOnlySpan<byte> data)
        {
            if (data.Length > limit - output.Length) throw new InvalidDataException("PDF exceeds configured limit.");
            output.Write(data);
        }
        void Text(string value) => Append(Encoding.Latin1.GetBytes(value));
        Text(Header);
        var offsets = new long[Count];
        for (int i = 1; i < Count; i++)
        {
            offsets[i] = output.Position;
            Text($"{i} 0 obj\n");
            var entry = objects[i];
            if (entry.Stream is { } data)
            {
                Text($"<< {entry.Dictionary} /Length {data.Length} >>\nstream\n");
                Append(data.Span);
                Text("\nendstream");
            }
            else Text(entry.Dictionary);
            Text("\nendobj\n");
        }
        var xref = output.Position;
        Text($"xref\n0 {Count}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            Text(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        string id = Convert.ToHexString(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length)).AsSpan(0, 16));
        Text($"trailer\n<< /Size {Count} /Root 1 0 R /ID [<{id}><{id}>] >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }
}
