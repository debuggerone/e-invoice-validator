// Checks the unambiguous rounded case of externally supplied effective prices.

using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected BR-FXEXT-16 effective-price cases without assuming an unprovided XML mapping or tolerance.</summary>
public static class FrenchInvoice15EffectivePriceSupplement
{
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string En = "urn:cen.eu:en16931:2017";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15EffectivePriceEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                return profiles.Length == 1 && !profiles[0].HasElements && profiles[0].Value is (En or Ctc) ? new(true, []) : Incomplete();
            }
            if (root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var profilesCii = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            if (profilesCii.Length != 1 || profilesCii[0].HasElements) return Incomplete();
            if (profilesCii[0].Value is En or Basic or Ctc) return new(true, []);
            if (profilesCii[0].Value != Fx || evidence is null || evidence.Lines is null || evidence.Lines.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
            var supplied = new Dictionary<string, FrenchInvoice15EffectivePriceLine>(evidence.Lines, StringComparer.Ordinal);
            if (supplied.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null)) return Incomplete();
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var currencies = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) || currencies[0].Value != evidence.CurrencyCode) return Incomplete();
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var indexed = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var documents = line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                var ids = documents.Length == 1 ? documents[0].Elements(ram + "LineID").Take(2).ToArray() : [];
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !indexed.TryAdd(ids[0].Value, line)) return Incomplete();
            }
            if (supplied.Keys.Any(key => !indexed.ContainsKey(key))) return Incomplete();
            var complete = true;
            foreach (var (id, line) in indexed)
            {
                if (!supplied.TryGetValue(id, out var facts)) { complete = false; continue; }
                if (!facts.Present)
                {
                    if (facts.Price is not null || facts.BaseQuantity is not null || facts.BaseUnitCode is not null) complete = false;
                    continue;
                }
                var deliveries = line.Elements(ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
                var quantities = deliveries.Length == 1 ? deliveries[0].Elements(ram + "BilledQuantity").Take(2).ToArray() : [];
                var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                var totals = settlements.Length == 1 ? settlements[0].Elements(ram + "SpecifiedTradeSettlementLineMonetarySummation").Take(2).ToArray() : [];
                var netAmounts = totals.Length == 1 ? totals[0].Elements(ram + "LineTotalAmount").Take(2).ToArray() : [];
                BigInteger price = 0, basis = 0, quantity = 0, net = 0;
                if (!FrenchInvoice15VatInclusiveSupplement.Number(facts.Price, 6, out price) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(facts.BaseQuantity, 4, out basis) || basis <= 0 ||
                    string.IsNullOrWhiteSpace(facts.BaseUnitCode) || quantities.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(quantities[0], 4, null, out quantity) ||
                    (string?)quantities[0].Attribute("unitCode") != facts.BaseUnitCode || netAmounts.Length != 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(netAmounts[0], 2, evidence.CurrencyCode, out net)) { complete = false; continue; }
                // A rounded equality demonstrates consistency. The source does not state
                // a discrepancy tolerance, so a nonmatch cannot establish a violation.
                if (FrenchInvoice15VatInclusiveSupplement.CompareRounded(price * quantity, basis * 10_000, net / 10_000) != true) complete = false;
            }
            return complete ? new(true, []) : Incomplete();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Effective-price consistency requires input-bound facts or a specified discrepancy tolerance.", "BR-FXEXT-16")]);
}
