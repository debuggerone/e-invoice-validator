using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 payable amount reconciliation.</summary>
public static class FrenchInvoice14PayableCalculation
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            // xs:decimal collapses surrounding XML whitespace. Normalize only
            // the mapped scalar amounts in a private copy before using the
            // shared strict-decimal reader; mixed content remains untouched.
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            var monetaryFields = isCii
                ? root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .SelectMany(settlement => settlement.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements()
                        .Where(field => field.Name == ram + "GrandTotalAmount" || field.Name == ram + "TotalPrepaidAmount" || field.Name == ram + "RoundingAmount" || field.Name == ram + "DuePayableAmount")
                        .Concat(settlement.Elements(ram + "SpecifiedFinancialAdjustment").Elements(ram + "ActualAmount")))
                : root.Elements(cac + "LegalMonetaryTotal").Elements()
                    .Where(field => field.Name == cbc + "TaxInclusiveAmount" || field.Name == cbc + "PrepaidAmount" || field.Name == cbc + "PayableRoundingAmount" || field.Name == cbc + "PayableAmount");
            foreach (var field in monetaryFields)
                if (!field.HasElements) field.Value = field.Value.Trim(' ', '\t', '\r', '\n');
            // For source values with at most two fractional digits, the UBL
            // BR-CO-16 rounding branches and exact decimal reconciliation agree.
            // Other precision, ambiguous fields and overflow remain incomplete.
            var normalized = FrenchReporting15DocumentBuilder.SerializeBounded(root, FrenchBoundedXml.Limits);
            var checkedAmounts = FrenchInvoice15PayableSupplement.Check(normalized);
            return new(checkedAmounts.Complete, checkedAmounts.Issues.Select(issue => issue with { Stage = "france-invoice-1.4" }).ToArray());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "The payable amount could not be reconciled for a registered 1.4 profile.")]);
}
