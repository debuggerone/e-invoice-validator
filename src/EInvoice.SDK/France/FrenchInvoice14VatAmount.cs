using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 VAT breakdown amount and category-zero checks.</summary>
public static class FrenchInvoice14VatAmount
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            var profile = profiles[0].Value;
            if (profile is not (en or ctc) && !(isCii && profile is (fx or basicWl))) return Incomplete();
            XElement[] breakdowns, currencies;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length != 1) return Incomplete();
                breakdowns = settlements.Elements(ram + "ApplicableTradeTax").Take(10001).ToArray();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
            }
            else
            {
                breakdowns = root.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Take(10001).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
            }
            if (breakdowns.Length > 10000 || currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value)) return Incomplete();
            var currency = currencies[0].Value;
            var issues = new List<Issue>();
            var complete = true;
            foreach (var breakdown in breakdowns)
            {
                var taxes = isCii ? [breakdown] : breakdown.Elements(cac + "TaxCategory").Take(2).ToArray();
                if (taxes.Length != 1) { complete = false; continue; }
                var tax = taxes[0];
                var types = isCii ? tax.Elements(ram + "TypeCode").Take(2).ToArray() : tax.Elements(cac + "TaxScheme").Elements(cbc + "ID").Take(2).ToArray();
                var typeKnown = types.Length == 1 && !types[0].HasElements && !string.IsNullOrWhiteSpace(types[0].Value);
                var rawVat = typeKnown && string.Equals(types[0].Value, "VAT", StringComparison.OrdinalIgnoreCase);
                var normalizedVat = typeKnown && string.Equals(types[0].Value.Trim(' ', '\t', '\r', '\n'), "VAT", StringComparison.OrdinalIgnoreCase);
                var categories = tax.Elements(isCii ? ram + "CategoryCode" : cbc + "ID").Take(2).ToArray();
                if (categories.Length > 1 || categories.Any(c => c.HasElements)) { complete = false; continue; }
                var category = categories.Length == 1 ? (isCii ? categories[0].Value : categories[0].Value.Trim(' ', '\t', '\r', '\n')) : null;
                var amountFields = breakdown.Elements(isCii ? ram + "CalculatedAmount" : cbc + "TaxAmount").Take(2).ToArray();
                decimal? Read(IEnumerable<XElement> candidates, bool currencySensitive)
                {
                    var values = candidates.Take(2).ToArray();
                    if (values.Length != 1 || values[0].HasElements || (currencySensitive && (string?)values[0].Attribute("currencyID") is string declared && declared != currency)) return null;
                    var text = values[0].Value.Trim(' ', '\t', '\r', '\n');
                    if (!FrenchCdar15Supplement.ValidAmount(text)) return null;
                    return FrenchReportingExactDecimal.Parse(text);
                }
                var amount = Read(amountFields, true);
                var zeroRule = category switch { "AE" => "BR-AE-09", "E" => "BR-E-09", "G" => "BR-G-09", "K" => "BR-IC-09", "O" => "BR-O-09", "Z" => "BR-Z-09", _ => null };
                // CII CTC disables O-09. Factur-X EXTENDED/BASIC-WL
                // select category-zero rules without a VAT-type predicate.
                if (isCii && profile == ctc && category == "O") zeroRule = null;
                var noTypePredicate = isCii && (profile is fx or basicWl || category == "Z");
                if (zeroRule is not null)
                {
                    if (!noTypePredicate && !typeKnown) complete = false;
                    else if (noTypePredicate || (isCii ? rawVat : normalizedVat))
                    {
                        if (amountFields.Length == 0) Add(zeroRule, "This VAT category requires a zero tax amount.");
                        else if (amount is null) complete = false;
                        else if (amount != 0m) Add(zeroRule, "This VAT category requires a zero tax amount.");
                    }
                }
                // Category-specific 09 rules have their own source contexts and
                // strict tolerance, independently of BR-CO-17.
                var categoryRule = isCii
                    ? (profile is not (ctc or fx) && category == "S" ? "BR-S-09" : null)
                    : normalizedVat ? category switch
                    {
                        "S" when profile == en => "BR-S-09",
                        "L" => "BR-AF-09", "M" => "BR-AG-09", _ => null
                    } : null;
                if (categoryRule is not null)
                {
                    var categoryRate = Read(tax.Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent"), false);
                    var categoryBasis = Read(breakdown.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount"), true);
                    if (categoryRate is null || categoryBasis is null || amount is null || Math.Abs(categoryBasis.Value) > 1_000_000_000_000m || Math.Abs(categoryRate.Value) > 10000m) complete = false;
                    else
                    {
                        var product = checked(Math.Abs(categoryBasis.Value) * categoryRate.Value);
                        // The CII S-09 expression multiplies by an untyped rate
                        // and therefore uses binary floating point in XPath.
                        // Near a half-integer the rounding decision is uncertain.
                        var fraction = product - decimal.Floor(product);
                        var binaryBound = (decimal)((double)Math.Abs(product) * 8.881784197001252e-16);
                        if (isCii && Math.Abs(fraction - 0.5m) <= binaryBound) complete = false;
                        else
                        {
                            var expectedCategory = decimal.Floor(checked(product + 0.5m)) / 100m;
                            if (!(checked(Math.Abs(amount.Value) - 1m) < expectedCategory && checked(Math.Abs(amount.Value) + 1m) > expectedCategory))
                                Add(categoryRule, "The VAT breakdown amount is outside its category-specific tolerance.");
                        }
                    }
                }
                else if (!isCii && category is "S" or "L" or "M" && !typeKnown) complete = false;
                // BR-CO-17 is disabled in both extended profiles. The 1.4 CII
                // source uses inclusive +/-1 bounds; UBL uses strict bounds.
                if (profile is ctc or fx) continue;
                if (!typeKnown) { complete = false; continue; }
                if (!normalizedVat) { complete = false; continue; }
                var rate = Read(tax.Elements(isCii ? ram + "RateApplicablePercent" : cbc + "Percent"), false);
                if (rate is null || amount is null) { complete = false; continue; }
                var roundedRate = decimal.Floor(checked(rate.Value + 0.5m));
                if (roundedRate == 0m)
                {
                    if (decimal.Floor(checked(amount.Value + 0.5m)) != 0m) Add("BR-CO-17", "The zero-rounded VAT rate requires a zero-rounded tax amount.");
                    continue;
                }
                var basis = Read(breakdown.Elements(isCii ? ram + "BasisAmount" : cbc + "TaxableAmount"), true);
                if (basis is null || Math.Abs(basis.Value) > 1_000_000_000_000m || Math.Abs(rate.Value) > 10000m) { complete = false; continue; }
                var expected = decimal.Floor(checked(Math.Abs(basis.Value) * rate.Value + 0.5m)) / 100m;
                var lower = checked(Math.Abs(amount.Value) - 1m);
                var upper = checked(Math.Abs(amount.Value) + 1m);
                var valid = isCii ? lower <= expected && upper >= expected : lower < expected && upper > expected;
                if (!valid) Add("BR-CO-17", "The VAT breakdown amount is outside the published calculation tolerance.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some VAT breakdown amount checks are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "VAT breakdown amounts could not be assessed unambiguously.")]);
}
