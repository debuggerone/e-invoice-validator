// Checks the French relationship between invoice date and payment due date.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Applies BR-FR-CO-07, including advance and already-paid invoice exceptions.</summary>
public static class FrenchInvoice15DueDateSupplement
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
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            IEnumerable<XElement> issues, due, processes, types;
            bool isCii;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                isCii = true;
                issues = root.Elements(cii + "ExchangedDocument").Elements(ram + "IssueDateTime").Elements(udt + "DateTimeString");
                due = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Elements(udt + "DateTimeString");
                processes = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID");
                types = root.Elements(cii + "ExchangedDocument").Elements(ram + "TypeCode");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                isCii = false;
                issues = root.Elements(cbc + "IssueDate");
                due = root.Elements(cbc + "DueDate").Concat(root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate"));
                processes = root.Elements(cbc + "ProfileID");
                types = root.Elements(root.Name.LocalName == "Invoice" ? cbc + "InvoiceTypeCode" : cbc + "CreditNoteTypeCode");
            }
            else return Incomplete();
            var dueValues = due.Take(2).ToArray();
            if (dueValues.Length == 0)
            {
                if (isCii && root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeSettlement")
                    .Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Any()) return Incomplete();
                return new(true, []);
            }
            var issueValues = issues.Take(2).ToArray();
            if (issueValues.Length != 1 || dueValues.Length != 1 || !ReadDate(issueValues[0], isCii, out var issueDate) ||
                !ReadDate(dueValues[0], isCii, out var dueDate)) return Incomplete();
            if (dueDate >= issueDate) return new(true, []);
            var processValues = processes.Take(2).ToArray();
            var typeValues = types.Take(2).ToArray();
            var process = UniqueValue(processValues);
            var type = UniqueValue(typeValues);
            if (type is "386" or "500" or "503" || process is "B2" or "S2" or "M2") return new(true, []);
            if (type is null || process is null) return Incomplete();
            return new(true, [new Issue("france-invoice-1.5", "error", "The due date precedes the invoice date without an applicable exception.", "BR-FR-CO-07")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static bool ReadDate(XElement value, bool cii, out DateOnly date)
    {
        date = default;
        return !value.HasElements && (!cii || (string?)value.Attribute("format") == "102") &&
            DateOnly.TryParseExact(value.Value, cii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static string? UniqueValue(XElement[] values) => values.Length == 1 && !values[0].HasElements &&
        !string.IsNullOrWhiteSpace(values[0].Value) ? values[0].Value : null;

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The due-date rule could not be established unambiguously.")]);
}
