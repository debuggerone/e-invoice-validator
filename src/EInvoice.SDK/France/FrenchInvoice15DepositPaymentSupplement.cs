// Compares the mapped due date with independently established advance-payment evidence.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Applies BR-FR-CO-06 using an externally established advance-payment date.</summary>
public static class FrenchInvoice15DepositPaymentSupplement
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, bool? knownAndDifferent, DateOnly? paymentDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            var type = FrenchInvoiceContext15.ReadDocumentType(xml);
            if (type is null) return Incomplete();
            if (type is not ("386" or "500" or "503")) return new(true, []);
            if (paymentDate is not null)
            {
                var issueDate = FrenchInvoiceContext15.ReadIssueDate(xml);
                if (issueDate is null) return Incomplete();
                var different = paymentDate != issueDate;
                if (knownAndDifferent is not null && knownAndDifferent != different) return Incomplete();
                knownAndDifferent = different;
            }
            if (knownAndDifferent is null) return Incomplete();
            if (knownAndDifferent == false) return new(true, []);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XElement[] dates;
            bool isCii = root.Name == cii + "CrossIndustryInvoice";
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (transactions.Length != 1 || settlements.Length != 1) return Incomplete();
                var containers = settlements.Elements(ram + "SpecifiedTradePaymentTerms").Elements(ram + "DueDateDateTime").Take(2).ToArray();
                dates = containers.Elements(udt + "DateTimeString").Take(2).ToArray();
                if (containers.Length > 1 || containers.Length > 0 && dates.Length == 0) return Incomplete();
            }
            else
                dates = root.Elements(cbc + "DueDate").Concat(root.Elements(cac + "PaymentMeans").Elements(cbc + "PaymentDueDate")).Take(2).ToArray();
            if (dates.Length == 0) return Error("The known different advance-payment date must be supplied as the due date.");
            if (dates.Length != 1 || dates[0].HasElements || (isCii && (string?)dates[0].Attribute("format") != "102") ||
                !DateOnly.TryParseExact(dates[0].Value, isCii ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var actualDue)) return Incomplete();
            if (paymentDate is null) return Incomplete();
            return actualDue == paymentDate ? new(true, []) : Error("The due date does not match the independently established advance-payment date.");
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Error(string message) => new(true, [new Issue("france-invoice-1.5", "error", message, "BR-FR-CO-06")]);
    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.5", "information", "The advance-payment date could not be established unambiguously.", "BR-FR-CO-06")]);
}
