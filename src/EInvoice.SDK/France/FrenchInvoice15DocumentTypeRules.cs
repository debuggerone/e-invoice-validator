// Checks AFNOR BR-FR-04 across current and preceding invoice types.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks mapped invoice and preceding-invoice type codes against the French 1.5 list.</summary>
public static class FrenchInvoice15DocumentTypeRules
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
            var issues = new List<Issue>();
            var complete = true;
            void Assess(IEnumerable<XElement> candidates, bool required)
            {
                var fields = candidates.Take(2).ToArray();
                if (fields.Length > 1 || fields.Any(field => field.HasElements)) { complete = false; return; }
                if (fields.Length == 0 && !required) return;
                if (fields.Length == 0 || !FrenchInvoice15IdentitySupplement.IsSupportedDocumentType(fields[0].Value))
                    issues.Add(new Issue("france-invoice-1.5", "error", "An invoice document type is not permitted by the French profile.", "BR-FR-04"));
            }
            var count = 0;
            void Reference(XElement reference, XName type)
            {
                if (++count > 10000 || issues.Count >= 998) { complete = false; return; }
                Assess(reference.Elements(type), false);
            }
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length > 1) complete = false;
                else Assess(documents.Elements(ram + "TypeCode"), true);
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length > 1) complete = false;
                else
                {
                    var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement")
                        .Concat(transactions.Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedLineTradeSettlement"));
                    foreach (var reference in settlements.Elements(ram + "InvoiceReferencedDocument").Take(10001))
                    {
                        if (issues.Count >= 998) { complete = false; break; }
                        Reference(reference, ram + "TypeCode");
                    }
                }
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                Assess(root.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")), true);
                var invoiceIds = root.Elements(cbc + "ID").Take(2).ToArray();
                var invoiceId = invoiceIds.Length == 1 && !invoiceIds[0].HasElements && !string.IsNullOrWhiteSpace(invoiceIds[0].Value) ? invoiceIds[0].Value : null;
                var exceeded = false;
                var inspected = 0;
                foreach (var parent in new[] { root }.Concat(root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine")))
                {
                    foreach (var billing in parent.Elements(cac + "BillingReference"))
                    {
                        foreach (var reference in billing.Elements(cac + "InvoiceDocumentReference"))
                        {
                            if (++inspected > 10000) { complete = false; exceeded = true; break; }
                            if (parent != root)
                            {
                                var status = reference.Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
                                var groupLines = billing.Elements(cac + "BillingReferenceLine").Take(2).ToArray();
                                if (status.Length > 1 || status.Any(element => element.HasElements) || groupLines.Length > 1)
                                { complete = false; continue; }
                                if (status.Length != 0 || groupLines.Length != 0)
                                {
                                    var referenceIds = reference.Elements(cbc + "ID").Take(2).ToArray();
                                    if (invoiceId is null || referenceIds.Length != 1 || referenceIds[0].HasElements || string.IsNullOrWhiteSpace(referenceIds[0].Value))
                                    { complete = false; continue; }
                                    if (referenceIds[0].Value == invoiceId) continue;
                                }
                            }
                            Reference(reference, cbc + "DocumentTypeCode");
                            if (count > 10000 || issues.Count >= 998) { exceeded = true; break; }
                        }
                        if (exceeded) break;
                    }
                    if (exceeded) break;
                }
            }
            else return Incomplete();
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "One or more document types could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.5", "information", "Document types could not be assessed unambiguously.")]);
}
