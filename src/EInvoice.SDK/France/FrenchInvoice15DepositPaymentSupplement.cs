// Compares the mapped due date with independently established advance-payment evidence.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated knowledge of an advance payment for the exact invoice bytes.</summary>
public sealed record FrenchDepositPayment15Evidence(string InputSha256, bool? IsDetermined, DateOnly? PaymentDate);

/// <summary>Applies BR-FR-CO-06 using an externally established advance-payment date.</summary>
public static class FrenchInvoice15DepositPaymentSupplement
{
    /// <summary>Checks independently authenticated payment facts bound to the exact source invoice.</summary>
    public static FrenchInvoice15BusinessResult CheckWithEvidence(byte[] xml, FrenchDepositPayment15Evidence evidence,
        bool? knownAndDifferent = null, DateOnly? legacyPaymentDate = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(evidence);
        if (xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Incomplete();
        var snapshot = (byte[])xml.Clone();
        if (!string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase)) return Incomplete();
        try
        {
            var type = FrenchInvoiceContext15.ReadDocumentType(snapshot);
            if (type is null) return Incomplete();
            if (type is not ("386" or "500" or "503")) return new(true, []);
            if (evidence.IsDetermined is null) return Incomplete();
            if (evidence.IsDetermined == false)
                return evidence.PaymentDate is null && legacyPaymentDate is null && knownAndDifferent != true ? new(true, []) : Incomplete();
            if (evidence.PaymentDate is null || legacyPaymentDate is not null && legacyPaymentDate != evidence.PaymentDate) return Incomplete();
            return Check(snapshot, knownAndDifferent, evidence.PaymentDate);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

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
                dates = FrenchUblDueDates.Read(root).Take(2).ToArray();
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
