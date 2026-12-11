using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EInvoice.Validation;

namespace EInvoice.SDK.Edifact;

public sealed record EdifactDirectoryValidation(bool StructureMatches, bool Complete, IReadOnlyList<Issue> Issues);

/// <summary>Loads pinned directory data supplied by the caller; no archive content is redistributed.</summary>
public sealed partial class EdifactDirectoryRules
{
    private const int MaxArchiveBytes = 2_000_000;
    private const int MaxMemberBytes = 5_000_000;
    private readonly IReadOnlyDictionary<string, DirectoryNode> messages;
    private readonly IReadOnlyDictionary<string, HashSet<string>> codes;
    private readonly IReadOnlyDictionary<string, SegmentRule> segmentRules;
    private readonly IReadOnlyDictionary<string, DataElementRule> dataElements;
    public EdifactDirectory Directory { get; }
    public string ArchiveSha256 { get; }

    private EdifactDirectoryRules(EdifactDirectory directory, string hash, Dictionary<string, DirectoryNode> messages, Dictionary<string, HashSet<string>> codes, Dictionary<string, SegmentRule> segmentRules, Dictionary<string, DataElementRule> dataElements)
    {
        Directory = directory; ArchiveSha256 = hash; this.messages = messages; this.codes = codes; this.segmentRules = segmentRules; this.dataElements = dataElements;
    }

    /// <summary>Reads only the specified pinned archive, without extracting files or fetching network resources.</summary>
    public static EdifactDirectoryRules Load(string path, EdifactDirectory directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var expected = directory switch
        {
            EdifactDirectory.D96A => "F5F308C81C28E34F15712AE94190B2F6A519121CF9B1B20D8207316B406120FF",
            EdifactDirectory.D22A => "1EA8CA9C8BB3EBA084BAC7AEF89DD0B6602C9C9CD3F7D4BAE485746866A6BC8E",
            _ => throw new ArgumentOutOfRangeException(nameof(directory))
        };
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= 0 || file.Length > MaxArchiveBytes) throw new InvalidDataException("Directory archive exceeds the allowed size.");
        using var copy = new MemoryStream();
        var fileBuffer = new byte[16_384]; int fileRead;
        while ((fileRead = file.Read(fileBuffer, 0, fileBuffer.Length)) != 0)
        {
            if (copy.Length + fileRead > MaxArchiveBytes) throw new InvalidDataException("Directory archive exceeds the allowed size.");
            copy.Write(fileBuffer, 0, fileRead);
        }
        if (copy.Length != file.Length) throw new InvalidDataException("Directory archive changed while being read.");
        var bytes = copy.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (hash != expected) throw new InvalidDataException("Directory archive hash does not match the pinned source.");
        using var outer = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var messageZip = Member(outer, directory == EdifactDirectory.D96A ? "d96a/TRMD.ZIP" : "edmd.zip");
        var codeZip = Member(outer, directory == EdifactDirectory.D96A ? "d96a/UNCL.ZIP" : "uncl.zip");
        var segmentZip = Member(outer, directory == EdifactDirectory.D96A ? "d96a/TRSD.ZIP" : "edsd.zip");
        var compositeZip = Member(outer, directory == EdifactDirectory.D96A ? "d96a/TRCD.ZIP" : "edcd.zip");
        var elementZip = Member(outer, directory == EdifactDirectory.D96A ? "d96a/TRED.ZIP" : "eded.zip");
        using var messageArchive = new ZipArchive(new MemoryStream(messageZip, writable: false), ZipArchiveMode.Read);
        using var codeArchive = new ZipArchive(new MemoryStream(codeZip, writable: false), ZipArchiveMode.Read);
        using var segmentArchive = new ZipArchive(new MemoryStream(segmentZip, writable: false), ZipArchiveMode.Read);
        using var compositeArchive = new ZipArchive(new MemoryStream(compositeZip, writable: false), ZipArchiveMode.Read);
        using var elementArchive = new ZipArchive(new MemoryStream(elementZip, writable: false), ZipArchiveMode.Read);
        var messageData = new Dictionary<string, DirectoryNode>(StringComparer.Ordinal);
        foreach (var name in new[] { "INVOIC", "ORDERS" })
        {
            var member = directory == EdifactDirectory.D96A ? "TRMD/" + name + "_D.96A" : name + "_D.22A";
            messageData.Add(name, ParseMessageTable(Decode(Member(messageArchive, member), directory)));
        }
        var codeText = directory == EdifactDirectory.D96A
            ? Decode(Member(codeArchive, "UNCL-1.96A"), directory) + "\n" + Decode(Member(codeArchive, "UNCL-2.96A"), directory)
            : Decode(Member(codeArchive, "UNCL.22A"), directory);
        var codeData = ParseCodeLists(codeText);
        var segmentText = Decode(Member(segmentArchive, directory == EdifactDirectory.D96A ? "TRSD.96A" : "EDSD.22A"), directory);
        var compositeText = Decode(Member(compositeArchive, directory == EdifactDirectory.D96A ? "TRCD.96A" : "EDCD.22A"), directory);
        var elementText = Decode(Member(elementArchive, directory == EdifactDirectory.D96A ? "TRED.96A" : "EDED.22A"), directory);
        var elements = ParseDataElements(elementText);
        var composites = ParseComposites(compositeText);
        var segmentData = ParseSegments(segmentText, elements, composites);
        return new EdifactDirectoryRules(directory, hash, messageData, codeData, segmentData, elements);
    }

    /// <summary>Checks the message segment sequence, cardinalities, component representations and available directory code lists.</summary>
    public EdifactDirectoryValidation Validate(byte[] interchange) => Validate(interchange, Array.Empty<EdifactExternalCodeList>());

    /// <summary>Checks a message with independently trusted, hash-verified external code lists.</summary>
    public EdifactDirectoryValidation Validate(byte[] interchange, IReadOnlyCollection<EdifactExternalCodeList> externalCodeLists)
    {
        ArgumentNullException.ThrowIfNull(externalCodeLists);
        if (externalCodeLists.Count > 256 || externalCodeLists.Any(x => x is null || x.Directory != Directory) ||
            externalCodeLists.GroupBy(x => (x.ElementId, x.CodeList, x.Agency)).Any(x => x.Count() > 1))
            return new(false, false, [new Issue("edifact-directory", "error", "External code-list identities must be unique and match the directory.")]);
        var external = externalCodeLists.ToArray();
        var raw = EdifactRaw.Read(interchange);
        if (!raw.Succeeded) return new(false, false, raw.Issues);
        var message = raw.Message!;
        if (message.Envelope.Directory != Directory) return new(false, false, [new Issue("edifact-directory", "error", "The message directory differs from the loaded directory.")]);
        var issues = new List<Issue>();
        if (Directory == EdifactDirectory.D96A)
            issues.Add(new Issue("edifact-directory", "warning", "The pinned D96A archive has not been compared with a directly obtained UNECE directory."));
        else
            issues.Add(new Issue("edifact-directory", "warning", "The D22A mirror has not been matched to a directly acquired UNECE original."));
        var tags = message.Segments.Skip(1).SkipLast(1).Select(s => s.Tag).ToArray();
        bool structure;
        try { structure = Matches(messages[message.MessageType], tags); }
        catch (InvalidDataException ex) { return new(false, false, [new Issue("edifact-directory", "error", ex.Message)]); }
        if (!structure) issues.Add(new Issue("edifact-directory", "error", "Segment order or repetition does not match the directory message table."));
        foreach (var segment in message.Segments)
        {
            if (issues.Count >= 1000) { issues.Add(new Issue("edifact-directory", "error", "Directory issue limit exceeded.")); break; }
            if (segment.Tag is "UNB" or "UNH" or "UNT" or "UNZ" or "UNS")
            {
                EdifactServiceSyntax.Validate(segment, message.Separators.Decimal, issues);
                continue;
            }
            if (!segmentRules.TryGetValue(segment.Tag, out var rule))
            {
                issues.Add(new Issue("edifact-directory", "warning", "No segment definition could be read for " + segment.Tag + "."));
                continue;
            }
            if (rule.DefinitionWarnings is { Count: > 0 })
                issues.Add(new Issue("edifact-directory", "warning", segment.Tag + ": " + string.Join("; ", rule.DefinitionWarnings)));
            ValidateSegment(segment, rule, message.Separators.Decimal, codes, issues, Directory, dataElements, external);
        }
        // Syntax version, directory provenance, external-list scope and partner rules require independent evidence.
        issues.Add(new Issue("edifact-directory", "warning", "External code-list scope, service syntax and partner business rules require independent verification."));
        return new(structure, false, issues);
    }

    private static byte[] Member(ZipArchive archive, string name)
    {
        var matches = archive.Entries.Where(e => e.FullName == name).ToArray();
        if (matches.Length != 1 || matches[0].Length is <= 0 or > MaxMemberBytes) throw new InvalidDataException("Missing, duplicate or oversized directory archive member: " + name);
        using var input = matches[0].Open(); using var output = new MemoryStream();
        var buffer = new byte[16_384]; int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + read > MaxMemberBytes) throw new InvalidDataException("Directory member exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        if (output.Length != matches[0].Length) throw new InvalidDataException("Directory member length does not match.");
        return output.ToArray();
    }
    private static string Decode(byte[] data, EdifactDirectory directory)
    {
        var text = Encoding.Latin1.GetString(data);
        // D96A segment tables use CP437 box-drawing bytes; text itself is not redistributed.
        return directory == EdifactDirectory.D96A ? text.Replace('\u00c4', '─').Replace('\u00bf', '┐').Replace('\u00b3', '│').Replace('\u00d9', '┘').Replace('\u00c1', '┴') : text;
    }

    internal sealed class DirectoryNode(string? tag, bool required, int max)
    {
        public string? Tag { get; } = tag;
        public bool Required { get; } = required;
        public int Max { get; } = max;
        public List<DirectoryNode> Children { get; } = new();
    }
    internal static DirectoryNode ParseMessageTable(string text)
    {
        var marker = text.LastIndexOf("4.3.1  Segment table", StringComparison.Ordinal);
        if (marker < 0) throw new InvalidDataException("Directory message table is missing.");
        var row = new Regex(@"^(?<pos>\d{4,5})\s+(?:[+*#|X-]\s+)?(?:(?<tag>[A-Z]{3})\s+|(?<group>.*?Segment group\s+\d+))(?<name>.*?)\s(?<status>[MC])\s+(?<max>\d+)(?<diagram>.*)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var root = new DirectoryNode(null, true, 1); var stack = new Stack<DirectoryNode>(); stack.Push(root); int rows = 0, lastPosition = 0;
        using var reader = new StringReader(text[(marker + 20)..]);
        while (reader.ReadLine() is { } line)
        {
            var match = row.Match(line);
            if (!match.Success)
            {
                if (line.Length >= 5 && char.IsAsciiDigit(line[0]) && char.IsAsciiDigit(line[1]) && char.IsAsciiDigit(line[2]) && char.IsAsciiDigit(line[3]) && (line[4] == ' ' || char.IsAsciiDigit(line[4])))
                    throw new InvalidDataException("An unrecognized directory message table row cannot be validated safely.");
                continue;
            }
            var position = int.Parse(match.Groups["pos"].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (position <= lastPosition) throw new InvalidDataException("Directory message table positions are out of order.");
            lastPosition = position;
            var group = match.Groups["group"].Success;
            var node = new DirectoryNode(group ? null : match.Groups["tag"].Value, match.Groups["status"].Value == "M", int.Parse(match.Groups["max"].Value, System.Globalization.CultureInfo.InvariantCulture));
            if (node.Max is < 1 or > 10_000_000 || ++rows > 5000) throw new InvalidDataException("Invalid directory cardinality.");
            stack.Peek().Children.Add(node);
            if (group) stack.Push(node);
            else
            {
                var diagram = match.Groups["diagram"].Value;
                var closures = diagram.Count(c => c is '+' or '┘' or '┴');
                while (closures-- > 0) { if (stack.Count <= 1) throw new InvalidDataException("Invalid directory group nesting."); stack.Pop(); }
                if (node.Tag == "UNT") break;
            }
        }
        if (stack.Count != 1 || root.Children.Count == 0 || root.Children[0].Tag != "UNH" || root.Children[^1].Tag != "UNT")
            throw new InvalidDataException("Directory message table is incomplete.");
        return root;
    }

    internal static Dictionary<string, HashSet<string>> ParseCodeLists(string text)
    {
        var header = new Regex(@"^[ \t]{0,7}(?:[+*#|X-]+[ \t]+)?(?<id>\d{4})[ \t]+[A-Za-z]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var entry = new Regex(@"^[ \t]{0,9}(?:[+*#|X-]+[ \t]+)?(?<value>[A-Z0-9]{1,3})[ \t]+[A-Za-z]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); HashSet<string>? active = null;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var h = header.Match(line);
            if (h.Success)
            {
                var id = h.Groups["id"].Value; active = new HashSet<string>(StringComparer.Ordinal);
                if (!result.TryAdd(id, active)) throw new InvalidDataException("Duplicate code list definition.");
                continue;
            }
            if (active is null || line.TrimStart().StartsWith("- ", StringComparison.Ordinal)) continue;
            var m = entry.Match(line);
            if (m.Success) active.Add(m.Groups["value"].Value);
        }
        foreach (var key in result.Where(x => x.Value.Count == 0).Select(x => x.Key).ToArray()) result.Remove(key);
        return result;
    }

    internal static bool Matches(DirectoryNode root, IReadOnlyList<string> tags)
    {
        const int maxStates = 250_000; var work = 0; var storedPositions = 0;
        var memo = new Dictionary<(DirectoryNode, int), HashSet<int>>();
        HashSet<int> Sequence(DirectoryNode node, int start)
        {
            var positions = new HashSet<int> { start };
            foreach (var child in node.Children)
            {
                var next = new HashSet<int>();
                foreach (var position in positions) next.UnionWith(Repeat(child, position));
                positions = next; if (positions.Count == 0) break;
            }
            return positions;
        }
        HashSet<int> Repeat(DirectoryNode node, int start)
        {
            if (memo.TryGetValue((node, start), out var cached)) return cached;
            var result = new HashSet<int>(); var current = new HashSet<int> { start };
            if (!node.Required) result.Add(start);
            for (var count = 1; count <= node.Max && current.Count > 0; count++)
            {
                var next = new HashSet<int>();
                foreach (var pos in current)
                {
                    if (++work > maxStates) throw new InvalidDataException("Directory validation exceeded the complexity limit.");
                    if (node.Tag is not null) { if (pos < tags.Count && tags[pos] == node.Tag) next.Add(pos + 1); }
                    else foreach (var end in Sequence(node, pos)) if (end > pos) next.Add(end);
                }
                result.UnionWith(next); current = next;
            }
            storedPositions += result.Count;
            if (storedPositions > maxStates) throw new InvalidDataException("Directory validation exceeded the complexity limit.");
            memo[(node, start)] = result;
            return result;
        }
        return Sequence(root, 0).Contains(tags.Count);
    }
}
