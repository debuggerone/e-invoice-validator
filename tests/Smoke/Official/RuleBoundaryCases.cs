// Generated probes are additional observations. They never replace a direct rule witness.
using System.Security.Cryptography;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class RuleBoundaryCases
{
    internal static object Observe(string profile, string version, string digest, byte[] seed,
        Func<byte[], Result> validate)
    {
        using var stream = new MemoryStream(seed, writable: false);
        var source = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        var results = new List<object>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool cii = source.Root!.Name.LocalName == "CrossIndustryInvoice";
        XNamespace fields = cii
            ? "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
            : "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var payable = fields + (cii ? "DuePayableAmount" : "PayableAmount");
        var gross = fields + (cii ? "GrandTotalAmount" : "TaxInclusiveAmount");
        var currency = fields + (cii ? "InvoiceCurrencyCode" : "DocumentCurrencyCode");
        foreach (var value in new[] { "-0.005", "-0.004", "0", "0.004", "0.005", "0.015", "999999999999.99" })
            Probe("payable:" + value, (payable, value));
        Probe("invalid-currency", (currency, "ZZZ"));
        Probe("currency-and-rounding", (currency, "ZZZ"), (payable, "0.005"));
        Probe("gross-and-payable", (gross, "0.005"), (payable, "-0.005"));
        return new { profile, version, seed = digest, observations = results };

        void Probe(string mutation, params (XName Name, string Value)[] edits)
        {
            var copy = new XDocument(source);
            foreach (var (name, value) in edits)
            {
                var nodes = copy.Descendants(name).Take(2).ToArray();
                if (nodes.Length != 1 || nodes[0].HasElements || nodes[0].Value == value) return;
                nodes[0].Value = value;
            }
            using var buffer = new MemoryStream();
            copy.Save(buffer, SaveOptions.DisableFormatting);
            var xml = buffer.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(xml)).ToLowerInvariant();
            if (hash == digest || !seen.Add(hash)) return;
            var result = validate(xml);
            if (!result.Complete && !result.RejectedDuringSchema)
                throw new InvalidDataException($"Incomplete boundary probe for {profile} / {mutation}.");
            results.Add(new
            {
                mutation, sha256 = hash, result.Outcome,
                findings = result.Issues.Select(i => new { i.Rule, i.Stage, i.Severity }).ToArray()
            });
        }
    }
}
