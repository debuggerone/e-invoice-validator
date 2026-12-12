using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 line-price allowance format and applicable UBL cardinality.</summary>
public static class FrenchInvoice14PriceAllowance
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
            const string extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profiles[0].Value is not (en or ctc) && !(isCii && profiles[0].Value is (extended or basicWl))) return Incomplete();
            var process = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ProfileID").Take(2).ToArray();
            bool? bidirectional = process.Length > 1 || process.Any(p => p.HasElements) ? null : process.Length == 0 ? false : process[0].Value.Trim(' ', '\t', '\r', '\n') is "S9" or "B9" or "M9";
            XElement[] lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var line in lines)
            {
                var adjustments = (isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "GrossPriceProductTradePrice").Elements(ram + "AppliedTradeAllowanceCharge") : line.Elements(cac + "Price").Elements(cac + "AllowanceCharge")).Take(10001).ToArray();
                if (adjustments.Length > 10000) { complete = false; continue; }
                var amountCount = 0;
                foreach (var adjustment in adjustments.Take(10000))
                {
                    var amounts = adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount").Take(10001).ToArray();
                    if (amounts.Length > 10000) { complete = false; continue; }
                    amountCount += amounts.Length;
                    if (isCii && amounts.Length > 1) complete = false;
                    foreach (var amount in amounts.Take(10000))
                    {
                        if (amount.HasElements) { complete = false; continue; }
                        var text = amount.Value.Trim(' ', '\t', '\r', '\n');
                        // The UBL stylesheet ignores an empty optional amount;
                        // it cannot establish a meaningful supplied allowance.
                        if (!isCii && text.Length == 0) { complete = false; continue; }
                        var unsigned = FrenchInvoice14GrossPrice.ValidFrenchFormat(text, false);
                        var signed = FrenchInvoice14GrossPrice.ValidFrenchFormat(text, true);
                        if (!signed || (!unsigned && bidirectional == false)) Add("BR-FR-DEC-03_BT-147", "The line-price adjustment has an invalid French 1.4 format.");
                        else if (!unsigned && bidirectional is null) complete = false;
                    }
                }
                // UBL-SR-37 is disabled in EXTENDED-CTC-FR; retain its
                // published EN16931-only cardinality and independent findings.
                if (!isCii && profiles[0].Value == en && amountCount > 1) Add("UBL-SR-37", "An EN16931 invoice line permits at most one price discount amount.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some line-price adjustments or billing context are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Line-price allowances could not be assessed unambiguously.")]);
}
