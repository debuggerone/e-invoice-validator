// Reviewed UBL corrections. Proposals are always regenerated from the original bytes and validation result.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Repair;

public sealed record RepairChange(string Id, string Path, string Before, string After, string Reason,
    string[] Requires, bool ReviewOnly);
public sealed record RepairPlan(string SourceSha256, string ManifestSha256, string Version,
    IReadOnlyList<RepairChange> Changes, string[] ReviewRules);
public sealed record RepairResult(RepairPlan Plan, Result Validation, byte[]? Xml);

public sealed class InvoiceRepair(string version, string manifestSha256, Func<byte[], CancellationToken, Task<Result>> validate)
{
    private static readonly XNamespace Basic = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Aggregate = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    public async Task<RepairResult> RunAsync(byte[] original, string[] selected, string? expectedSource = null,
        string? expectedManifest = null, CancellationToken cancellation = default)
    {
        if (original.Length is 0 or > 8_000_000 || selected.Length > 16 || selected.Distinct().Count() != selected.Length)
            throw new InvalidDataException("Invalid document size or duplicate change selection.");
        var input = original.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(input));
        if (selected.Length > 0 && (expectedSource != hash || expectedManifest != manifestSha256))
            throw new InvalidDataException("The invoice or rule package has changed.");
        var parsed = InvoiceXml.Read(input);
        if (!parsed.Succeeded || parsed.Document is not { } model)
            throw new InvalidDataException("A readable invoice is required.");
        using var reader = XmlReader.Create(new MemoryStream(input, false), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8_000_000
        });
        var xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        var root = xml.Root!;
        if (root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            throw new InvalidDataException("Select a UBL invoice or credit note.");
        if (xml.Descendants().Any(n => n.Name.LocalName is "Signature" or "UBLExtensions" or "SignatureInformation"))
            throw new InvalidDataException("Signed and extended documents require manual review.");
        var initial = await validate(input.ToArray(), cancellation);
        if (initial.Outcome == "incomplete") throw new InvalidDataException("Incomplete source validation.");
        var changes = new List<RepairChange>();
        var edits = new Dictionary<string, Action>();
        var totals = root.Elements(Aggregate + "LegalMonetaryTotal").ToArray();
        if (totals.Length == 1 && model.CurrencyCode is { Length: 3 } currency &&
            model.TaxAccountingCurrencyCode == null && parsed.UnsupportedPaths.Count == 0)
        {
            var amounts = totals[0].Elements(Basic + "LineExtensionAmount").ToArray();
            if (amounts.Length == 1 && !amounts[0].HasElements)
            {
                var node = amounts[0];
                const string path = "cac:LegalMonetaryTotal/cbc:LineExtensionAmount";
                if (node.Attribute("currencyID") == null && root.Elements(Basic + "DocumentCurrencyCode").Count() == 1)
                {
                    changes.Add(new("currency", path + "/@currencyID", "", currency, "Copy the unique document currency.", [], false));
                    edits["currency"] = () => node.SetAttributeValue("currencyID", currency);
                }
                var amount = InvoiceArithmetic.Explain(model, initial.Issues).SingleOrDefault(x => x.Rule == "BR-CO-10");
                if (amount != null && ((string?)node.Attribute("currencyID") ?? currency) == currency)
                {
                    var value = amount.Expected.ToString("0.00", CultureInfo.InvariantCulture);
                    changes.Add(new("line-sum", path, node.Value, value, amount.Formula,
                        edits.ContainsKey("currency") ? ["currency"] : [], false));
                    edits["line-sum"] = () => node.Value = value;
                }
                else if (node.Value != node.Value.Trim() && decimal.TryParse(node.Value.Trim(),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                {
                    changes.Add(new("format", path, node.Value, node.Value.Trim(), "Remove surrounding decimal whitespace.", [], false));
                    edits["format"] = () => node.Value = node.Value.Trim();
                }
            }
        }
        var review = initial.Issues.Where(i => i.Rule != "BR-CO-10" || !edits.ContainsKey("line-sum"))
            .Select(i => i.Rule ?? i.Stage).Distinct().ToArray();
        var plan = new RepairPlan(hash, manifestSha256, version, changes, review);
        if (selected.Length == 0) return new(plan, initial, null);
        foreach (var id in selected)
        {
            if (id == null || !edits.ContainsKey(id) || changes.Single(c => c.Id == id).Requires.Except(selected).Any())
                throw new InvalidDataException("Unknown change or missing dependency.");
        }
        foreach (var change in changes.Where(c => selected.Contains(c.Id))) edits[change.Id]();
        using var output = new MemoryStream();
        xml.Save(output, SaveOptions.DisableFormatting);
        var candidate = output.ToArray();
        var final = await validate(candidate.ToArray(), cancellation);
        return new(plan, final, final.IsValid && final.Profile == initial.Profile ? candidate : null);
    }
}
