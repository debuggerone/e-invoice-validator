// Extracts selected cancellation-target facts from caller-supplied prior XML.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Extracts facts for correction evidence without authenticating the prior invoice or its seller.</summary>
public static class FrenchCorrectionPriorDocumentReader
{
    /// <param name="sellerMatches">The caller's independently verified seller-identity comparison.</param>
    public static FrenchCorrectionPriorDocument Read(byte[] xml, bool sellerMatches)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) throw new InvalidDataException("Prior invoice exceeds the input limit.");
        var snapshot = (byte[])xml.Clone();
        var root = FrenchBoundedXml.Load(snapshot);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        XElement? id, type, gross, currency;
        XElement[] lines;
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        if (isCii)
        {
            var document = One(root, cii + "ExchangedDocument");
            id = One(document, ram + "ID");
            type = One(document, ram + "TypeCode");
            var transaction = One(root, cii + "SupplyChainTradeTransaction");
            var settlement = One(transaction, ram + "ApplicableHeaderTradeSettlement");
            gross = One(One(settlement, ram + "SpecifiedTradeSettlementHeaderMonetarySummation"), ram + "GrandTotalAmount");
            currency = One(settlement, ram + "InvoiceCurrencyCode");
            lines = (transaction?.Elements(ram + "IncludedSupplyChainTradeLineItem") ?? []).Take(10001).ToArray();
        }
        else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                 root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
        {
            id = One(root, cbc + "ID");
            type = One(root, cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
            gross = One(One(root, cac + "LegalMonetaryTotal"), cbc + "TaxInclusiveAmount");
            currency = One(root, cbc + "DocumentCurrencyCode");
            lines = root.Elements().Where(e => e.Name == cac + "InvoiceLine" || e.Name == cac + "CreditNoteLine").Take(10001).ToArray();
        }
        else throw new InvalidDataException("Expected a prior CII or UBL invoice.");
        var invoiceId = Required(id);
        var documentType = Required(type);
        var date = FrenchInvoiceContext15.ReadIssueDate(snapshot);
        if (!FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(documentType) || date is null || !Amount(gross, out var grossAmount) ||
            (gross?.Attribute("currencyID") is { } code && (currency is null || Required(currency) != code.Value)))
            throw new InvalidDataException("Prior document identity, date or total is missing or ambiguous.");
        decimal positive = 0m, negative = 0m;
        var known = lines.Length is > 0 and <= 10000;
        foreach (var line in lines)
        {
            XElement? value;
            if (isCii)
            {
                var document = One(line, ram + "AssociatedDocumentLineDocument");
                var subtype = One(document, ram + "LineStatusReasonCode");
                if (subtype is not null && Required(subtype) != "DETAIL" || One(document, ram + "ParentLineID") is not null) { known = false; break; }
                value = One(One(One(line, ram + "SpecifiedLineTradeSettlement"), ram + "SpecifiedTradeSettlementLineMonetarySummation"), ram + "LineTotalAmount");
            }
            else
            {
                if (line.Elements(cac + "BillingReference").Any(r => r.Element(cac + "BillingReferenceLine") is not null ||
                    r.Element(cac + "InvoiceDocumentReference")?.Element(cbc + "DocumentStatusCode") is not null)) { known = false; break; }
                value = One(line, cbc + "LineExtensionAmount");
            }
            if (!Amount(value, out var amount) || (value?.Attribute("currencyID") is { } lineCurrency && (currency is null || Required(currency) != lineCurrency.Value))) { known = false; break; }
            try
            {
                if (amount < 0) negative = checked(negative - amount);
                else positive = checked(positive + amount);
            }
            catch (OverflowException) { known = false; break; }
        }
        return new(invoiceId, date.Value, sellerMatches, documentType, grossAmount, known ? negative > positive : null)
            { SourceSha256 = Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant() };
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (fields.Length > 1) throw new InvalidDataException("Ambiguous prior invoice field.");
        return fields.SingleOrDefault();
    }

    private static string Required(XElement? field)
    {
        if (field is null || field.HasElements || string.IsNullOrWhiteSpace(field.Value)) throw new InvalidDataException("Missing prior invoice field.");
        return field.Value;
    }

    private static bool Amount(XElement? field, out decimal result)
    {
        result = 0;
        return field is not null && !field.HasElements && FrenchCdar15Supplement.ValidAmount(field.Value) &&
            decimal.TryParse(field.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);
    }
}
