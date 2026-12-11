// Checks the contextual Factur-X price-change relationship.

using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks the information-only price-change rule using source prices and optional line classifications.</summary>
public static class FrenchInvoice15PriceChangeSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15PriceChangeEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var ublProfiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                return ublProfiles.Length == 1 && !ublProfiles[0].HasElements && ublProfiles[0].Value is (En or Ctc) ? new(true, []) : Incomplete();
            }
            if (root.Name != Cii + "CrossIndustryInvoice") return Incomplete();
            var profiles = root.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "GuidelineSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            if (profiles[0].Value is En or Basic or Ctc) return new(true, []);
            if (profiles[0].Value != Fx) return Incomplete();
            if (evidence is not null && (evidence.Lines is null || evidence.Lines.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase))) return Incomplete();
            var supplied = evidence is null ? new Dictionary<string, bool>(StringComparer.Ordinal) : new Dictionary<string, bool>(evidence.Lines, StringComparer.Ordinal);
            if (supplied.Keys.Any(string.IsNullOrWhiteSpace)) return Incomplete();
            if (evidence?.MissingBases is { Count: > 10000 }) return Incomplete();
            var externalBases = evidence?.MissingBases is null ? new Dictionary<string, FrenchInvoice15PriceChangeBases>(StringComparer.Ordinal) :
                new Dictionary<string, FrenchInvoice15PriceChangeBases>(evidence!.MissingBases!, StringComparer.Ordinal);
            if (externalBases.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null ||
                !supplied.TryGetValue(entry.Key, out var applies) || !applies)) return Incomplete();
            var transactions = root.Elements(Cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var currencies = transactions[0].Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            var lines = transactions[0].Elements(Ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var indexed = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var documents = line.Elements(Ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                var ids = documents.Length == 1 ? documents[0].Elements(Ram + "LineID").Take(2).ToArray() : [];
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value) || !indexed.TryAdd(ids[0].Value, line)) return Incomplete();
            }
            if (supplied.Keys.Any(key => !indexed.ContainsKey(key))) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var (id, line) in indexed)
            {
                var classificationKnown = supplied.TryGetValue(id, out var isPriceChange);
                if (classificationKnown && !isPriceChange) continue;
                externalBases.TryGetValue(id, out var missingBases);
                var agreements = line.Elements(Ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                if (agreements.Length != 1) { complete = false; continue; }
                void CheckPrices(string elementName, bool required)
                {
                    var groups = agreements[0].Elements(Ram + elementName).Take(10001).ToArray();
                    if (groups.Length > 10000 || groups.Any(group => group.Elements(Ram + "TypeCode").Take(2).Count() > 1 ||
                        group.Elements(Ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value)))) { complete = false; return; }
                    var applied = groups.Where(group => !group.Elements(Ram + "TypeCode").Any()).Take(2).ToArray();
                    var newer = groups.Where(group => (string?)group.Element(Ram + "TypeCode") == "AAK").Take(2).ToArray();
                    var older = groups.Where(group => (string?)group.Element(Ram + "TypeCode") == "AAL").Take(2).ToArray();
                    FrenchInvoice15ExternalPriceBase?[] fallback = elementName == "NetPriceProductTradePrice"
                        ? [missingBases?.NetApplied, missingBases?.NetNew, missingBases?.NetOld]
                        : [missingBases?.GrossApplied, missingBases?.GrossNew, missingBases?.GrossOld];
                    if (!required && applied.Length == 0 && newer.Length == 0 && older.Length == 0)
                    {
                        if (fallback.Any(item => item is not null)) complete = false;
                        return;
                    }
                    if (applied.Length != 1 || newer.Length != 1 || older.Length != 1) { complete = false; return; }
                    var compared = new[] { applied[0], newer[0], older[0] };
                    var values = new BigInteger[3];
                    var bases = new BigInteger[3];
                    var units = new string[3];
                    var amountsOk = true;
                    var basesOk = true;
                    for (var index = 0; index < compared.Length; index++)
                    {
                        var amounts = compared[index].Elements(Ram + "ChargeAmount").Take(2).ToArray();
                        if (amounts.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(amounts[0], 6, currencies[0].Value, out values[index])) amountsOk = false;
                        var quantities = compared[index].Elements(Ram + "BasisQuantity").Take(2).ToArray();
                        if (quantities.Length == 0 && fallback[index] is { } external)
                        {
                            if (!FrenchInvoice15VatInclusiveSupplement.Number(external.Quantity, 4, out bases[index]) || bases[index] <= 0 ||
                                string.IsNullOrWhiteSpace(external.UnitCode)) basesOk = false;
                            else units[index] = external.UnitCode;
                        }
                        else if (quantities.Length != 1 || fallback[index] is not null ||
                            !FrenchInvoice15VatInclusiveSupplement.Number(quantities[0], 4, null, out bases[index]) || bases[index] <= 0 ||
                            string.IsNullOrWhiteSpace((string?)quantities[0].Attribute("unitCode"))) basesOk = false;
                        else units[index] = (string)quantities[0].Attribute("unitCode")!;
                    }
                    if (!amountsOk || !basesOk) complete = false;
                    if (basesOk && (bases[0] != bases[1] || bases[0] != bases[2] || units[0] != units[1] || units[0] != units[2]))
                    {
                        if (classificationKnown) Report(line, "The compared " + elementName + " prices do not use the same price base quantity and unit, using any caller-supplied bases.");
                        else complete = false;
                    }
                    else if (basesOk && amountsOk && values[0] != values[1] - values[2])
                    {
                        if (classificationKnown) Report(line, "The applied " + elementName + " price differs from the new price minus the old price, using any caller-supplied bases.");
                        else complete = false;
                    }
                }
                void Report(XElement location, string message)
                {
                    var position = (IXmlLineInfo)location;
                    issues.Add(new Issue("france-invoice-1.5", "information", message, "BR-FXEXT-15")
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                }
                CheckPrices("NetPriceProductTradePrice", true);
                CheckPrices("GrossPriceProductTradePrice", false);
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some price-change lines require classification or unambiguous amounts and price bases."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Price-change checks require a recognized profile and, for Factur-X Extended, bound line classifications.", "BR-FXEXT-15")]);
}
