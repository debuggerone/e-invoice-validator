// Preserves typed CII price source groups when Flux 10.1 cannot represent their metadata.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One source CII price group with TypeCode; positions are zero-based within the invoice and its line.</summary>
public sealed record FrenchReporting14TypedPriceSnapshot(int SourceLineIndex, int SourcePriceIndex, string PriceXml);

internal static class FrenchReporting14TypedPriceInventory
{
    internal static (bool Complete, IReadOnlyList<FrenchReporting14TypedPriceSnapshot> Prices) Capture(byte[] invoice, XmlInputLimits limits)
    {
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(invoice);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            if (root.Name != cii + "CrossIndustryInvoice") return (false, []);
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return (false, []);
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return (false, []);
            var snapshots = new List<FrenchReporting14TypedPriceSnapshot>();
            var examined = 0;
            long characters = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                var agreements = lines[index].Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                // A price ordinal is only meaningful with one unambiguous agreement.
                if (agreements.Length > 1) return (false, []);
                var prices = agreements.Elements().Where(price => price.Name == ram + "NetPriceProductTradePrice" || price.Name == ram + "GrossPriceProductTradePrice");
                var ordinal = 0;
                foreach (var price in prices)
                {
                    if (++examined > 10000) return (false, []);
                    if (price.Elements(ram + "TypeCode").Any())
                    {
                        // Return the entire source group, not a selected value or
                        // guessed equivalence to the single untyped report price.
                        var xml = price.ToString(SaveOptions.DisableFormatting);
                        characters += xml.Length;
                        if (characters > limits.MaxCharacters) return (false, []);
                        snapshots.Add(new(index, ordinal, xml));
                    }
                    ordinal++;
                }
            }
            return (true, snapshots.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return (false, []);
        }
    }
}
