// Checks the CII representation of the shared VAT-inclusive net-price basis.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the mapped shared price basis in BR-FXEXT-17.</summary>
public static class FrenchInvoice15PriceBasisSupplement
{
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string En = "urn:cen.eu:en16931:2017";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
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
            var ids = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            if (ids.Length != 1 || ids[0].HasElements) return Incomplete();
            if (ids[0].Value is En or Basic or Ctc) return new(true, []);
            if (ids[0].Value != Fx) return Incomplete();
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var complete = true;
            foreach (var line in lines)
            {
                var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                if (agreements.Length > 1) { complete = false; continue; }
                if (agreements.Length == 0) continue;
                var prices = agreements[0].Elements(ram + "NetPriceProductTradePrice").Take(10001).ToArray();
                if (prices.Length > 10000 || prices.Any(price => price.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                    price.Elements(ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value))))
                { complete = false; continue; }
                // The annex maps both applied amounts to the same price group and
                // BasisQuantity. Typed groups are not assumed to be applied prices.
                var typedInclusive = prices.Where(price => price.Elements(ram + "TypeCode").Any()).Any(price => price.Elements(ram + "IncludedTradeTax").Any());
                var applied = prices.Where(price => !price.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                if (applied.Length > 1) { complete = false; continue; }
                if (applied.Length == 0) { if (typedInclusive) complete = false; continue; }
                var taxes = applied[0].Elements(ram + "IncludedTradeTax").Take(10001).ToArray();
                if (taxes.Length > 10000 || taxes.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                    type.HasElements || string.IsNullOrWhiteSpace(type.Value))) { complete = false; continue; }
                var vat = taxes.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                if (vat.Length == 0) continue;
                var exclusive = applied[0].Elements(ram + "ChargeAmount").Take(2).ToArray();
                var inclusive = vat.Length == 1 ? vat[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                var bases = applied[0].Elements(ram + "BasisQuantity").Take(2).ToArray();
                if (vat.Length != 1 || exclusive.Length != 1 || inclusive.Length != 1 || bases.Length > 1 ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(exclusive[0], 6, null, out _) ||
                    !FrenchInvoice15VatInclusiveSupplement.Number(inclusive[0], 6, null, out _) ||
                    (bases.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(bases[0], 4, null, out var basis) || basis <= 0 ||
                        string.IsNullOrWhiteSpace((string?)bases[0].Attribute("unitCode"))))) complete = false;
            }
            return complete ? new(true, []) : Incomplete();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The applied VAT-inclusive price basis cannot be established unambiguously.", "BR-FXEXT-17")]);
}
