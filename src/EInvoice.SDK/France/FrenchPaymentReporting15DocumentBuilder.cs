// Builds selected French invoice and transaction payment reporting fields.

using System.Globalization;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One payment subtotal expressed in EUR at the stated VAT rate.</summary>
public sealed record FrenchPaymentReporting15Subtotal(decimal VatRate, decimal AmountEur);

/// <summary>A flow 10.2 payment referencing an individual invoice.</summary>
public sealed record FrenchInvoicePayment15(string InvoiceId, DateOnly InvoiceDate, DateOnly PaymentDate,
    IReadOnlyList<FrenchPaymentReporting15Subtotal> Subtotals);

/// <summary>A flow 10.4 payment for aggregated transactions.</summary>
public sealed record FrenchTransactionPayment15(DateOnly PaymentDate, IReadOnlyList<FrenchPaymentReporting15Subtotal> Subtotals);

/// <summary>Builds selected payment report fields; complete schema and business conformance are not asserted.</summary>
public static class FrenchPaymentReporting15DocumentBuilder
{
    public static FrenchReporting15Document Create(FrenchReporting15Envelope envelope,
        IReadOnlyList<FrenchInvoicePayment15> invoicePayments, IReadOnlyList<FrenchTransactionPayment15> transactionPayments,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(invoicePayments);
        ArgumentNullException.ThrowIfNull(transactionPayments);
        var limits = inputLimits ?? new XmlInputLimits();
        using var limitScope = FrenchBoundedXml.UseLimits(limits);
        if ((long)invoicePayments.Count + transactionPayments.Count is 0 or > 10000)
            throw new InvalidDataException("The payment report requires a bounded nonempty set of payments.");
        var report = new XElement("PaymentsReport", new XElement("ReportPeriod",
            new XElement("StartDate", Date(envelope.PeriodStart)), new XElement("EndDate", Date(envelope.PeriodEnd))));
        var subtotalCount = 0;
        XElement Payment(DateOnly date, IReadOnlyList<FrenchPaymentReporting15Subtotal> subtotals)
        {
            ArgumentNullException.ThrowIfNull(subtotals);
            if (subtotals.Count == 0 || (long)subtotalCount + subtotals.Count > 10000)
                throw new InvalidDataException("The payment subtotals are missing or exceed the configured limit.");
            subtotalCount += subtotals.Count;
            var result = new XElement("Payment", new XElement("Date", Date(date)));
            foreach (var subtotal in subtotals)
            {
                if (subtotal is null || decimal.Round(subtotal.AmountEur, 6) != subtotal.AmountEur)
                    throw new InvalidDataException("A payment subtotal is missing or exceeds six decimal places.");
                var amount = subtotal.AmountEur.ToString("0.######", CultureInfo.InvariantCulture);
                if (amount.Count(c => c != '.') > 19) throw new InvalidDataException("A payment amount exceeds 19 positions.");
                var rate = FrenchReporting15Mapping.MapReportingVatRate("S", subtotal.VatRate);
                result.Add(new XElement("SubTotals", new XElement("TaxPercent", rate.ToString("0.##", CultureInfo.InvariantCulture)),
                    new XElement("CurrencyCode", "EUR"), new XElement("Amount", amount)));
            }
            return result;
        }
        foreach (var invoice in invoicePayments)
        {
            if (invoice is null || invoice.InvoiceId is null || !FrenchPaymentReporting15Validator.ValidInvoiceId(invoice.InvoiceId))
                throw new InvalidDataException("A payment invoice identifier is missing or invalid.");
            report.Add(new XElement("Invoice", new XElement("InvoiceID", invoice.InvoiceId), new XElement("IssueDate", Date(invoice.InvoiceDate)),
                Payment(invoice.PaymentDate, invoice.Subtotals)));
        }
        foreach (var transaction in transactionPayments)
        {
            if (transaction is null) throw new InvalidDataException("A payment transaction is missing.");
            report.Add(new XElement("Transactions", Payment(transaction.PaymentDate, transaction.Subtotals)));
        }
        var root = new XElement("Report", FrenchReporting15DocumentBuilder.CreateReportDocument(envelope), report);
        var bytes = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        var timing = FrenchReporting15Supplement.CheckXmlTiming(bytes, envelope.ControlDate);
        var payment = FrenchPaymentReporting15Validator.Check(bytes, envelope.ControlDate);
        if (!timing.Complete || timing.Issues.Count != 0 || !payment.Complete || payment.Issues.Count != 0)
            throw new InvalidDataException("The selected payment report checks did not pass.");
        return FrenchReporting15DocumentBuilder.CheckSelectedSchema(bytes, limits, schema);
    }

    private static string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
