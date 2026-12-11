// Checks selected unambiguous paired CII prices and price adjustments.

using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks zero-rate VAT-inclusive pairs and exact matches at nonzero rates.</summary>
public static class FrenchInvoice15ZeroVatPriceSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml) => Check(xml, null);

    /// <summary>Checks typed groups using caller-authenticated VAT treatment for each exact line, price kind and type.</summary>
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15TypedPriceVatEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                return profiles.Length == 1 && !profiles[0].HasElements && profiles[0].Value == En ? new(true, []) : Incomplete();
            }
            if (root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var profilesCii = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            if (profilesCii.Length != 1 || profilesCii[0].HasElements) return Incomplete();
            var profile = profilesCii[0].Value;
            if (profile is En or Basic) return new(true, []);
            if (profile is not (Ctc or Fx)) return Incomplete();
            var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
            if (transactions.Length != 1) return Incomplete();
            var currencies = transactions[0].Elements(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            var lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            var evidenceUsable = evidence is not null && evidence.Lines is not null && evidence.Lines.Count <= 10000 &&
                string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase) &&
                evidence.CurrencyCode == currencies[0].Value;
            if (evidence is not null && !evidenceUsable) complete = false;
            var lineIds = new Dictionary<XElement, string>();
            var idCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var ids = line.Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) continue;
                lineIds.Add(line, ids[0].Value);
                idCounts[ids[0].Value] = idCounts.GetValueOrDefault(ids[0].Value) + 1;
            }
            var usedEvidence = new HashSet<(string Line, string Kind, string Type)>();
            foreach (var line in lines)
            {
                var agreements = line.Elements(ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
                if (agreements.Length > 1) { complete = false; continue; }
                if (agreements.Length == 0) continue;
                var settlements = line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray();
                var taxes = settlements.Length == 1 ? settlements[0].Elements(ram + "ApplicableTradeTax").Take(10001).ToArray() : [];
                System.Numerics.BigInteger lineRate = 0;
                string? lineCategory = null;
                var rateKnown = settlements.Length == 1 && taxes.Length <= 10000 && taxes.All(tax =>
                    tax.Elements(ram + "TypeCode").Take(2).ToArray() is [var type] && !type.HasElements && !string.IsNullOrWhiteSpace(type.Value));
                if (rateKnown)
                {
                    var vat = taxes.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                    var rates = vat.Length == 1 ? vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                    var categories = vat.Length == 1 ? vat[0].Elements(ram + "CategoryCode").Take(2).ToArray() : [];
                    lineCategory = categories.Length == 1 && !categories[0].HasElements ? categories[0].Value : null;
                    rateKnown = categories.Length <= 1 && !categories.Any(category => category.HasElements || string.IsNullOrWhiteSpace(category.Value)) &&
                        ((rates.Length == 0 && lineCategory == "O") || (rates.Length == 1 &&
                        FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out lineRate) && lineRate >= 0 && lineCategory != "O"));
                }
                void Pair(XElement owner, XName exclusiveName, XName taxName,
                    System.Numerics.BigInteger expectedRate, string? expectedCategory, bool treatmentKnown, bool typed, bool supplied)
                {
                    var taxGroups = owner.Elements(taxName).Take(10001).ToArray();
                    if (taxGroups.Length > 10000 || taxGroups.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                        type.HasElements || string.IsNullOrWhiteSpace(type.Value))) { complete = false; return; }
                    var vat = taxGroups.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
                    if (vat.Length == 0) return;
                    var exclusive = owner.Elements(exclusiveName).Take(2).ToArray();
                    var inclusive = vat.Length == 1 ? vat[0].Elements(ram + "GrandTotalAmount").Take(2).ToArray() : [];
                    var rates = vat.Length == 1 ? vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray() : [];
                    var categories = vat.Length == 1 ? vat[0].Elements(ram + "CategoryCode").Take(2).ToArray() : [];
                    if (vat.Length != 1 || exclusive.Length != 1 || inclusive.Length != 1 ||
                        rates.Length > 1 || (rates.Length == 1 && (expectedCategory == "O" || !FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out var localRate) || !treatmentKnown || localRate != expectedRate)) ||
                        categories.Length > 1 || (categories.Length == 1 && (categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value) || categories[0].Value != expectedCategory)) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(exclusive[0], 6, currencies[0].Value, out var withoutVat) ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(inclusive[0], 6, currencies[0].Value, out var withVat) || !treatmentKnown)
                    { complete = false; return; }
                    if (expectedRate != 0)
                    {
                        // Exact equality establishes consistency without choosing a rounding rule.
                        if (expectedCategory is null || withoutVat * (100_000_000 + expectedRate) != withVat * 100_000_000) complete = false;
                        return;
                    }
                    if (withoutVat == withVat) return;
                    // With no specified unit-price rounding scale, a difference
                    // is decisive only when the possible rounding intervals do not overlap.
                    static System.Numerics.BigInteger Quantum(XElement amount)
                    {
                        var point = amount.Value.IndexOf('.');
                        var digits = point < 0 ? 0 : amount.Value.Length - point - 1;
                        return System.Numerics.BigInteger.Pow(10, 6 - digits);
                    }
                    var exclusiveQuantum = Quantum(exclusive[0]);
                    var inclusiveQuantum = Quantum(inclusive[0]);
                    if (System.Numerics.BigInteger.Abs(2 * (withoutVat - withVat)) <= exclusiveQuantum + inclusiveQuantum)
                    { complete = false; return; }
                    if (issues.Count >= 1000) { complete = false; return; }
                    var position = (IXmlLineInfo)owner;
                    issues.Add(new Issue("france-invoice-1.5", "information", typed ? (supplied ? "A typed price or adjustment including VAT differs from its corresponding amount using the caller-supplied zero VAT treatment." : "A typed price or adjustment including VAT differs from its corresponding amount using the source VAT treatment.") : "A price or price adjustment including VAT differs from its corresponding amount at a zero VAT rate.", profile == Fx ? "BR-FXEXT-26" : "BR-FREXT-26")
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                }
                foreach (var name in new[] { "NetPriceProductTradePrice", "GrossPriceProductTradePrice" })
                {
                    var groups = agreements[0].Elements(ram + name).Take(10001).ToArray();
                    if (groups.Length > 10000 || groups.Any(group => group.Elements(ram + "TypeCode").Take(2).Count() > 1 ||
                        group.Elements(ram + "TypeCode").Any(code => code.HasElements || string.IsNullOrWhiteSpace(code.Value)))) { complete = false; continue; }
                    var typedCounts = groups.Select(group => (string?)group.Element(ram + "TypeCode"))
                        .Where(type => type is not null).GroupBy(type => type!, StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
                    foreach (var typedGroup in groups.Where(group => group.Elements(ram + "TypeCode").Any()))
                    {
                        var relevant = typedGroup.Elements(ram + "IncludedTradeTax").Any() ||
                            (name == "GrossPriceProductTradePrice" && typedGroup.Elements(ram + "AppliedTradeAllowanceCharge").Elements(ram + "CategoryTradeTax").Any());
                        if (!relevant) continue;
                        var typeCode = (string?)typedGroup.Element(ram + "TypeCode");
                        if (profile != Fx || typeCode is not ("AAK" or "AAL") || typedCounts.GetValueOrDefault(typeCode) != 1)
                        { complete = false; continue; }
                        var supplied = false;
                        System.Numerics.BigInteger typedRate = 0;
                        string? typedCategory = null;
                        if (evidenceUsable && lineIds.TryGetValue(line, out var lineId) && idCounts[lineId] == 1 &&
                            evidence!.Lines!.TryGetValue(lineId, out var facts) && facts is not null)
                        {
                            var treatments = name == "NetPriceProductTradePrice" ? facts.NetPrices : facts.GrossPrices;
                            if (treatments is not null && treatments.TryGetValue(typeCode, out var treatment))
                            {
                                if (treatment is null || !FrenchInvoice15VatInclusiveSupplement.Number(treatment.Rate, 2, out typedRate) || typedRate < 0 ||
                                    string.IsNullOrWhiteSpace(treatment.CategoryCode)) complete = false;
                                else
                                {
                                    typedCategory = treatment.CategoryCode;
                                    supplied = true;
                                    usedEvidence.Add((lineId, name, typeCode));
                                }
                            }
                        }
                        if (!supplied && !TrySourceTreatment(typedGroup, name == "GrossPriceProductTradePrice", ram, out typedRate, out typedCategory))
                        { complete = false; continue; }
                        var typedBases = typedGroup.Elements(ram + "BasisQuantity").Take(2).ToArray();
                        if (typedBases.Length > 1 || (typedBases.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(typedBases[0], 4, null, out var typedBasis) || typedBasis <= 0 ||
                            string.IsNullOrWhiteSpace((string?)typedBases[0].Attribute("unitCode"))))) { complete = false; continue; }
                        Pair(typedGroup, ram + "ChargeAmount", ram + "IncludedTradeTax", typedRate, typedCategory, true, true, supplied);
                        if (name != "GrossPriceProductTradePrice") continue;
                        var typedAdjustments = typedGroup.Elements(ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
                        if (typedAdjustments.Length > 10000) { complete = false; continue; }
                        foreach (var adjustment in typedAdjustments)
                        {
                            var containers = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                            var indicators = containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                            if (indicators.Length != 1 || indicators[0].HasElements || indicators[0].Value.Trim() is not ("true" or "false" or "1" or "0"))
                            { complete = false; continue; }
                            Pair(adjustment, ram + "ActualAmount", ram + "CategoryTradeTax", typedRate, typedCategory, true, true, supplied);
                        }
                    }
                    var applied = groups.Where(group => !group.Elements(ram + "TypeCode").Any()).Take(2).ToArray();
                    if (applied.Length > 1) { complete = false; continue; }
                    if (applied.Length == 0) continue;
                    var bases = applied[0].Elements(ram + "BasisQuantity").Take(2).ToArray();
                    if (bases.Length > 1 || (bases.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(bases[0], 4, null, out var basis) || basis <= 0 ||
                        string.IsNullOrWhiteSpace((string?)bases[0].Attribute("unitCode"))))) { complete = false; continue; }
                    Pair(applied[0], ram + "ChargeAmount", ram + "IncludedTradeTax", lineRate, lineCategory, rateKnown, false, false);
                    if (name != "GrossPriceProductTradePrice") continue;
                    var adjustments = applied[0].Elements(ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
                    if (adjustments.Length > 10000) { complete = false; continue; }
                    foreach (var adjustment in adjustments)
                    {
                        var indicators = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                        var flags = indicators.Length == 1 ? indicators[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                        if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0"))
                        { complete = false; continue; }
                        Pair(adjustment, ram + "ActualAmount", ram + "CategoryTradeTax", lineRate, lineCategory, rateKnown, false, false);
                    }
                }
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (evidenceUsable)
                foreach (var entry in evidence!.Lines!)
                {
                    if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null ||
                        !idCounts.TryGetValue(entry.Key, out var lineCount) || lineCount != 1 ||
                        ((entry.Value.NetPrices is null or { Count: 0 }) && (entry.Value.GrossPrices is null or { Count: 0 })))
                    { complete = false; continue; }
                    foreach (var (kind, map) in new[] { ("NetPriceProductTradePrice", entry.Value.NetPrices), ("GrossPriceProductTradePrice", entry.Value.GrossPrices) })
                    {
                        if (map is null) continue;
                        if (map.Count > 10000 || map.Any(item => item.Value is null || !usedEvidence.Contains((entry.Key, kind, item.Key)))) complete = false;
                    }
                }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some VAT-inclusive price pairs require unambiguous inputs or additional treatment and rounding criteria."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static bool TrySourceTreatment(XElement group, bool gross, XNamespace ram,
        out System.Numerics.BigInteger rate, out string? category)
    {
        rate = 0;
        category = null;
        var found = false;
        var owners = new List<(XElement Owner, XName TaxName)> { (group, ram + "IncludedTradeTax") };
        if (gross)
        {
            var adjustments = group.Elements(ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
            if (adjustments.Length > 10000) return false;
            owners.AddRange(adjustments.Select(a => (a, ram + "CategoryTradeTax")));
        }
        foreach (var (owner, taxName) in owners)
        {
            var taxes = owner.Elements(taxName).Take(10001).ToArray();
            if (taxes.Length > 10000 || taxes.Any(tax => tax.Elements(ram + "TypeCode").Take(2).ToArray() is not [var type] ||
                type.HasElements || string.IsNullOrWhiteSpace(type.Value))) return false;
            var vat = taxes.Where(tax => (string?)tax.Element(ram + "TypeCode") == "VAT").Take(2).ToArray();
            if (vat.Length == 0) continue;
            if (vat.Length != 1) return false;
            var rates = vat[0].Elements(ram + "RateApplicablePercent").Take(2).ToArray();
            var categories = vat[0].Elements(ram + "CategoryCode").Take(2).ToArray();
            if (categories.Length != 1 || categories[0].HasElements || string.IsNullOrWhiteSpace(categories[0].Value)) return false;
            System.Numerics.BigInteger currentRate = 0;
            if (!((rates.Length == 0 && categories[0].Value == "O") || (rates.Length == 1 && categories[0].Value != "O" &&
                FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out currentRate) && currentRate >= 0))) return false;
            if (found && (rate != currentRate || category != categories[0].Value)) return false;
            rate = currentRate;
            category = categories[0].Value;
            found = true;
        }
        return found;
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "VAT-inclusive price pairs could not be assessed for this invoice.")]);
}
