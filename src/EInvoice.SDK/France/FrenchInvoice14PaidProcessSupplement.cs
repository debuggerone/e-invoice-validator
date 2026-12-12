using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated payment date bound to exact invoice bytes.</summary>
public sealed record FrenchInvoice14PaymentEvidence(string InputSha256, DateOnly PaymentDate);

/// <summary>Checks published 1.4 already-paid process totals and payment date (BR-FR-CO-09).</summary>
public static class FrenchInvoice14PaidProcessSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice14PaymentEvidence? evidence = null)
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
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            var process = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ProfileID").Take(2).ToArray();
            if (process.Length != 1 || process[0].HasElements || string.IsNullOrWhiteSpace(process[0].Value)) return Incomplete();
            if (process[0].Value is not ("B2" or "S2" or "M2")) return new(true, []);
            XElement[] totals, currencies, dates;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (tx.Length != 1 || settlements.Length > 1) return Incomplete();
                totals = settlements.Elements(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Take(2).ToArray();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                var wrappers = settlements.Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Take(2).ToArray();
                if (wrappers.Length > 1 || wrappers.Any(w => w.Elements().Take(2).Count() != 1 || w.Elements().Any(v => v.Name != udt + "DateTimeString" && v.Name != udt + "DateTime"))) return Incomplete();
                dates = wrappers.Elements().Take(2).ToArray();
            }
            else
            {
                totals = root.Elements(cac + "LegalMonetaryTotal").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                dates = isInvoice ? root.Elements(cbc + "DueDate").Take(2).ToArray() : root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate").Take(2).ToArray();
            }
            if (totals.Length > 1) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            decimal? ReadAmount(XName name)
            {
                var fields = totals.Elements(name).Take(2).ToArray();
                if (fields.Length > 1 || fields.Any(f => f.HasElements)) { complete = false; return null; }
                if (fields.Length == 0 || string.IsNullOrWhiteSpace(fields[0].Value))
                {
                    issues.Add(new Issue("france-invoice-1.4", "error", "An already-paid invoice requires gross, prepaid and payable amounts.", "BR-FR-CO-09"));
                    return null;
                }
                if (!FrenchCdar15Supplement.ValidAmount(fields[0].Value) || !decimal.TryParse(fields[0].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)) { complete = false; return null; }
                var currency = (string?)fields[0].Attribute("currencyID");
                if (currency is not null && (currencies.Length != 1 || currencies[0].HasElements || currencies[0].Value != currency)) { complete = false; return null; }
                return value;
            }
            var gross = ReadAmount(isCii ? ram + "GrandTotalAmount" : cbc + "TaxInclusiveAmount");
            var paid = ReadAmount(isCii ? ram + "TotalPrepaidAmount" : cbc + "PrepaidAmount");
            var due = ReadAmount(isCii ? ram + "DuePayableAmount" : cbc + "PayableAmount");
            if (gross is not null && paid is not null && gross != paid) issues.Add(new Issue("france-invoice-1.4", "error", "The prepaid amount must equal the tax-inclusive total.", "BR-FR-CO-09"));
            if (due is not null && due != 0) issues.Add(new Issue("france-invoice-1.4", "error", "The payable amount must be zero for an already-paid invoice.", "BR-FR-CO-09"));
            if (dates.Length == 0) issues.Add(new Issue("france-invoice-1.4", "error", "An already-paid invoice requires the payment date as its due date.", "BR-FR-CO-09"));
            else if (dates.Length > 1 || dates[0].HasElements) complete = false;
            else
            {
                DateOnly parsed;
                if (!(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(dates[0], out parsed) : FrenchInvoice15DateSupplement.TryReadUblDate(dates[0], out parsed))) complete = false;
                else if (evidence is null || evidence.InputSha256 is null || !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase)) complete = false;
                else if (parsed != evidence.PaymentDate) issues.Add(new Issue("france-invoice-1.4", "error", "The due date does not match the independently established payment date.", "BR-FR-CO-09"));
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Payment totals or input-bound payment-date evidence are incomplete."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Already-paid invoice context could not be established unambiguously.")]);
}
