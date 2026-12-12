using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 due-date ordering and its advance/already-paid exceptions.</summary>
public static class FrenchInvoice14DueDateSupplement
{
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
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            XElement[] issueDates, dueDates, types, processes;
            if (isCii)
            {
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (contexts.Length > 1 || documents.Length > 1 || tx.Length > 1 || settlements.Length > 1) return Incomplete();
                var dueWrappers = settlements.Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Take(2).ToArray();
                if (dueWrappers.Length == 0) return new(true, []);
                var issueWrappers = documents.Elements(ram + "IssueDateTime").Take(2).ToArray();
                if (dueWrappers.Length != 1 || issueWrappers.Length != 1) return Incomplete();
                issueDates = issueWrappers.Elements().Take(2).ToArray();
                dueDates = dueWrappers.Elements().Take(2).ToArray();
                if (issueDates.Any(d => d.Name != udt + "DateTimeString" && d.Name != udt + "DateTime") || dueDates.Any(d => d.Name != udt + "DateTimeString" && d.Name != udt + "DateTime")) return Incomplete();
                types = documents.Elements(ram + "TypeCode").Take(2).ToArray();
                processes = contexts.Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
            }
            else
            {
                dueDates = isInvoice ? root.Elements(cbc + "DueDate").Take(2).ToArray() : root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate").Take(2).ToArray();
                if (dueDates.Length == 0) return new(true, []);
                issueDates = root.Elements(cbc + "IssueDate").Take(2).ToArray();
                types = root.Elements(cbc + (isInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
                processes = root.Elements(cbc + "ProfileID").Take(2).ToArray();
            }
            if (issueDates.Length != 1 || dueDates.Length != 1) return Incomplete();
            DateOnly issue, due;
            if (!(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(issueDates[0], out issue) : FrenchInvoice15DateSupplement.TryReadUblDate(issueDates[0], out issue)) ||
                !(isCii ? FrenchInvoice15DateSupplement.TryReadCiiDateTime(dueDates[0], out due) : FrenchInvoice15DateSupplement.TryReadUblDate(dueDates[0], out due))) return Incomplete();
            if (due >= issue) return new(true, []);
            static string? Value(XElement[] fields) => fields.Length == 1 && !fields[0].HasElements && !string.IsNullOrWhiteSpace(fields[0].Value) ? fields[0].Value : null;
            var type = Value(types);
            var process = Value(processes);
            if (type is "386" or "500" or "503" || process is "B2" or "S2" or "M2") return new(true, []);
            if (type is null || process is null) return Incomplete();
            return new(true, [new Issue("france-invoice-1.4", "error", "The due date precedes the invoice date without an applicable exception.", "BR-FR-CO-07")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Due-date ordering could not be assessed unambiguously.")]);
}
