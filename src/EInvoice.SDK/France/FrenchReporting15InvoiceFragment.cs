// Maps a structured invoice view to the invoice portion of a French flow 10.1 document.

using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Builds selected AFNOR 1.5 flow 10.1 invoice fields, without a reporting envelope.</summary>
/// <remarks>The result contains selected fields only; it is not a lossless conversion, validated document, or complete filing.</remarks>
public static class FrenchReporting15InvoiceFragment
{
    public static XElement Create(FrenchReportingView15 view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.IssueDate is null || string.IsNullOrWhiteSpace(view.InvoiceId) || string.IsNullOrWhiteSpace(view.InvoiceCurrency) ||
            string.IsNullOrWhiteSpace(view.Framework) || view.Details.Count == 0 || view.TaxBreakdowns.Count == 0 ||
            view.Details.Count > 10_000 || view.TaxBreakdowns.Count > 10_000)
            throw new InvalidDataException("Required reporting invoice fields are missing.");
        var vat = FrenchReporting15Mapping.SelectReportingVatAmount(view.InvoiceCurrency, view.VatAmount, view.AccountingCurrency, view.AccountingCurrencyVatAmount);
        var invoice = new XElement("Invoice",
            new XElement("ID", view.InvoiceId), new XElement("IssueDate", Date(view.IssueDate.Value)),
            new XElement("TypeCode", view.InvoiceType), new XElement("CurrencyCode", view.InvoiceCurrency));
        if (view.DueDate is DateOnly due) invoice.Add(new XElement("DueDate", Date(due)));
        if (view.VatDueDateCode is not null) invoice.Add(new XElement("TaxDueDateTypeCode", view.VatDueDateCode));
        foreach (var note in view.Notes)
        {
            var element = new XElement("IncludedNote");
            if (note.SubjectCode is not null) element.Add(new XElement("Subject", note.SubjectCode));
            element.Add(new XElement("Content", note.Content));
            invoice.Add(element);
        }
        invoice.Add(new XElement("BusinessProcess", new XElement("ID", view.Framework),
            new XElement("TypeID", string.IsNullOrWhiteSpace(view.ProfileId) ? "urn.cpro.gouv.fr:1p0:ereporting" : view.ProfileId)));
        if (view.PreviousInvoiceId is not null)
        {
            var reference = new XElement("ReferencedDocument", new XElement("ID", view.PreviousInvoiceId));
            if (view.PreviousInvoiceDate is DateOnly date) reference.Add(new XElement("IssueDate", Date(date)));
            invoice.Add(reference);
        }
        invoice.Add(Party("Seller", view.Seller), Party("Buyer", view.Buyer));
        if (view.Delivery is FrenchReportingDelivery15 delivery)
        {
            var element = new XElement("Delivery");
            if (delivery.ActualDate is DateOnly actualDate) element.Add(new XElement("Date", Date(actualDate)));
            if (delivery.Street is not null || delivery.AdditionalStreet is not null || delivery.City is not null || delivery.PostCode is not null || delivery.Country is not null)
            {
                var location = new XElement("Location");
                if (delivery.Street is not null) location.Add(new XElement("LineOne", delivery.Street));
                if (delivery.AdditionalStreet is not null) location.Add(new XElement("LineTwo", delivery.AdditionalStreet));
                if (delivery.City is not null) location.Add(new XElement("CityName", delivery.City));
                if (delivery.PostCode is not null) location.Add(new XElement("PostalZone", delivery.PostCode));
                if (delivery.Country is not null) location.Add(new XElement("CountryId", delivery.Country));
                element.Add(location);
            }
            if (element.HasElements) invoice.Add(element);
        }
        invoice.Add(new XElement("MonetaryTotal", new XElement("TaxExclusiveAmount", Amount(view.NetAmount)),
            new XElement("TaxAmount", new XAttribute("CurrencyCode", "EUR"), Amount(vat))));
        foreach (var tax in view.TaxBreakdowns)
        {
            if (string.IsNullOrWhiteSpace(tax.CategoryCode)) throw new InvalidDataException("A reporting VAT category is required.");
            var rate = FrenchReporting15Mapping.MapReportingVatRate(tax.CategoryCode, tax.Rate);
            var category = new XElement("TaxCategory", new XElement("Code", tax.CategoryCode), new XElement("Percent", Number(rate)));
            if (!string.IsNullOrEmpty(tax.ExemptionReason)) category.Add(new XElement("TaxExemptionReason", tax.ExemptionReason));
            if (!string.IsNullOrEmpty(tax.ExemptionCode)) category.Add(new XElement("TaxExemptionReasonCode", tax.ExemptionCode));
            invoice.Add(new XElement("TaxSubTotal", new XElement("TaxableAmount", Amount(tax.TaxableAmount)),
                new XElement("TaxAmount", Amount(tax.TaxAmount)), category));
        }
        foreach (var detail in view.Details)
        {
            if (detail.Quantity is null || string.IsNullOrWhiteSpace(detail.QuantityUnit) || string.IsNullOrWhiteSpace(detail.Description) ||
                detail.GrossUnitPrice is null || detail.PriceBaseQuantity is not (null or 1m) ||
                detail.LineCharges.Count != 0 || detail.LineAllowances.Count != 0)
                throw new InvalidDataException("A reporting line has missing or unsupported fields.");
            var line = new XElement("Line", new XElement("BilledQuantity", new XAttribute("UnitCode", detail.QuantityUnit), Number(detail.Quantity.Value)));
            var price = new XElement("Price", new XElement("PriceAmount", Number(detail.UnitPrice)));
            if (detail.Charges.Count != 0 || detail.Allowances.Count != 0)
                price.Add(new XElement("AllowanceChargeAmount", Number(FrenchReporting15Mapping.MapItemPriceAdjustment(detail.Allowances, detail.Charges))));
            price.Add(new XElement("AllowanceChargeBaseAmount", Number(detail.GrossUnitPrice.Value)));
            line.Add(price, new XElement("Product", new XElement("Name", detail.Description)));
            invoice.Add(line);
        }
        return invoice;
    }

    private static XElement Party(string name, FrenchReportingParty15 party)
    {
        if (string.IsNullOrWhiteSpace(party.Id) || string.IsNullOrWhiteSpace(party.IdScheme))
            throw new InvalidDataException("A reporting party identifier and scheme are required.");
        var result = new XElement(name, new XElement("CompanyId", new XAttribute("schemeId", party.IdScheme), party.Id));
        if (!string.IsNullOrWhiteSpace(party.VatId)) result.Add(new XElement("TaxRegistrationId", new XAttribute("qualifyingId", "VAT"), party.VatId));
        if (!string.IsNullOrWhiteSpace(party.Country)) result.Add(new XElement("PostalAddress", new XElement("CountryId", party.Country)));
        return result;
    }

    private static string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Amount(decimal value) => decimal.Round(value, 2) == value ? Number(value) : throw new InvalidDataException("Reporting amounts may have at most two decimals.");
}
