using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 VAT exemption-code list checks.</summary>
public static class FrenchInvoice14VatExemptionCodes
{
    // Shared values from the pinned 1.4 EN16931/CTC assertion and the
    // Factur-X BASIC-WL, EN16931 and EXTENDED code databases.
    private static readonly HashSet<string> Codes = new("VATEX-EU-79-C VATEX-EU-132 VATEX-EU-132-1A VATEX-EU-132-1B VATEX-EU-132-1C VATEX-EU-132-1D VATEX-EU-132-1E VATEX-EU-132-1F VATEX-EU-132-1G VATEX-EU-132-1H VATEX-EU-132-1I VATEX-EU-132-1J VATEX-EU-132-1K VATEX-EU-132-1L VATEX-EU-132-1M VATEX-EU-132-1N VATEX-EU-132-1O VATEX-EU-132-1P VATEX-EU-132-1Q VATEX-EU-135-1 VATEX-EU-143 VATEX-EU-143-1A VATEX-EU-143-1B VATEX-EU-143-1C VATEX-EU-143-1D VATEX-EU-143-1E VATEX-EU-143-1F VATEX-EU-143-1FA VATEX-EU-143-1G VATEX-EU-143-1H VATEX-EU-143-1I VATEX-EU-143-1J VATEX-EU-143-1K VATEX-EU-143-1L VATEX-EU-144 VATEX-EU-146-1E VATEX-EU-159 VATEX-EU-309 VATEX-EU-148 VATEX-EU-148-A VATEX-EU-148-B VATEX-EU-148-C VATEX-EU-148-D VATEX-EU-148-E VATEX-EU-148-F VATEX-EU-148-G VATEX-EU-151 VATEX-EU-151-1A VATEX-EU-151-1AA VATEX-EU-151-1B VATEX-EU-151-1C VATEX-EU-151-1D VATEX-EU-151-1E VATEX-EU-G VATEX-EU-O VATEX-EU-IC VATEX-EU-AE VATEX-EU-D VATEX-EU-F VATEX-EU-I VATEX-EU-J VATEX-FR-FRANCHISE VATEX-FR-CNWVAT VATEX-EU-153 VATEX-FR-CGI261-1 VATEX-FR-CGI261-2 VATEX-FR-CGI261-3 VATEX-FR-CGI261-4 VATEX-FR-CGI261-5 VATEX-FR-CGI261-7 VATEX-FR-CGI261-8 VATEX-FR-CGI261A VATEX-FR-CGI261B VATEX-FR-CGI261C-1 VATEX-FR-CGI261C-2 VATEX-FR-CGI261C-3 VATEX-FR-CGI261D-1 VATEX-FR-CGI261D-1BIS VATEX-FR-CGI261D-2 VATEX-FR-CGI261D-3 VATEX-FR-CGI261D-4 VATEX-FR-CGI261E-1 VATEX-FR-CGI261E-2 VATEX-FR-CGI277A VATEX-FR-CGI275 VATEX-FR-298SEXDECIESA VATEX-FR-CGI295 VATEX-FR-AE".Split(' '), StringComparer.Ordinal);

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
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
            var issues = new List<Issue>();
            var complete = true;
            var seen = 0;
            void Assess(IEnumerable<XElement> fields, string rule, bool exactFx, bool sharedEn = false)
            {
                foreach (var field in fields)
                {
                    if (++seen > 10000) { complete = false; break; }
                    if (field.HasElements) { complete = false; continue; }
                    var raw = field.Value;
                    var normalized = raw.Trim(' ', '\t', '\r', '\n');
                    // The two EN16931 CII packages share a profile identifier:
                    // FNFE normalizes, whereas Factur-X compares raw text.
                    if (sharedEn && raw != normalized) { complete = false; continue; }
                    if (exactFx && raw.Length == 0) continue;
                    var code = exactFx ? raw : normalized;
                    if (Codes.Contains(code)) continue;
                    if (sharedEn && code.Length == 0) { complete = false; continue; }
                    if (issues.Count >= 999) { complete = false; continue; }
                    issues.Add(new Issue("france-invoice-1.4", "error", "The VAT exemption code is outside the published 1.4 list.", rule));
                }
            }
            if (!isCii)
                Assess(root.Descendants(cbc + "TaxExemptionReasonCode").Take(10001), "BR-CL-22", false);
            else if (profile == ctc)
                Assess(root.Descendants(ram + "ExemptionReasonCode").Take(10001), "BR-CL-22", false);
            else
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length > 1) return Incomplete();
                var header = settlements.Elements(ram + "ApplicableTradeTax").Elements(ram + "ExemptionReasonCode");
                if (profile == en)
                {
                    Assess(header, "BR-CL-22", false, true);
                    // Other CII EN16931 paths have different executable coverage
                    // between the two packages sharing the same guideline ID.
                    var headerSet = header.ToHashSet();
                    foreach (var other in root.Descendants(ram + "ExemptionReasonCode").Where(field => !headerSet.Contains(field)).Take(10001))
                    {
                        if (++seen > 10000 || other.HasElements) { complete = false; continue; }
                        var raw = other.Value; var value = raw.Trim(' ', '\t', '\r', '\n');
                        if (raw != value || !Codes.Contains(value)) complete = false;
                    }
                }
                else
                {
                    Assess(header, profile == basicWl ? "FX-SCH-A-000181" : "FX-SCH-A-000855", true);
                    if (profile == fx)
                    {
                        Assess(settlements.Elements(ram + "SpecifiedAdvancePayment").Elements(ram + "IncludedTradeTax").Elements(ram + "ExemptionReasonCode"), "FX-SCH-A-000956", true);
                        var adjustments = settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                        if (adjustments.Length > 10000) complete = false;
                        foreach (var adjustment in adjustments.Take(10000))
                        {
                            var flags = adjustment.Elements(ram + "ChargeIndicator").Elements(udt + "Indicator").Take(2).ToArray();
                            // Multiple indicators make the official selector ambiguous.
                            if (flags.Length > 1) complete = false;
                            if (flags.Any(flag => flag.HasElements)) { complete = false; continue; }
                            if (flags.Any(flag => flag.Value == "false")) Assess(adjustment.Elements(ram + "CategoryTradeTax").Elements(ram + "ExemptionReasonCode"), "FX-SCH-A-000967", true);
                            if (flags.Any(flag => flag.Value == "true")) Assess(adjustment.Elements(ram + "CategoryTradeTax").Elements(ram + "ExemptionReasonCode"), "FX-SCH-A-000976", true);
                        }
                        var lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                        if (lines.Length > 10000) complete = false;
                        Assess(lines.Take(10000).SelectMany(line => line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "NetPriceProductTradePrice").Elements(ram + "IncludedTradeTax").Elements(ram + "ExemptionReasonCode")), "FX-SCH-A-001065", true);
                        Assess(lines.Take(10000).SelectMany(line => line.Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "ApplicableTradeTax").Elements(ram + "ExemptionReasonCode")), "FX-SCH-A-001130", true);
                    }
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some VAT exemption codes or package-specific contexts are ambiguous."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "VAT exemption codes could not be assessed unambiguously.")]);
}
