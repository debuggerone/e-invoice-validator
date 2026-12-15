// Maps a structured invoice view to the invoice portion of a French flow 10.1 document.

using System.Globalization;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>Builds selected AFNOR 1.5 flow 10.1 invoice fields, without a reporting envelope.</summary>
/// <remarks>The result contains selected fields only; it is not a lossless conversion, validated document, or complete filing.</remarks>
public static class FrenchReporting15InvoiceFragment
{
    public static XElement Create(FrenchReportingView15 view) => Create(view, rejectTruncation: false);

    internal static XElement Create(FrenchReportingView15 view, bool rejectTruncation)
    {
        // Standalone fragments retain the specified shortening semantics. Complete
        // documents require the caller to resolve overlong fields before submission.
        string MapText(string value, int maximum = 1024)
        {
            if (!rejectTruncation) return FrenchReporting15Mapping.TruncateReportingText(value, maximum);
            if (!FrenchBoundedXml.ExceedsCharacterLimit(value, maximum)) return value;
            var rule = maximum switch
            {
                255 => "BR-FR-MAP-17",
                1024 => "BR-FR-MAP-18",
                10 => "BR-FR-MAP-19",
                100 => "BR-FR-MAP-20",
                _ => throw new ArgumentOutOfRangeException(nameof(maximum))
            };
            throw new InvalidDataException($"Reporting text would exceed {maximum} characters ({rule}).");
        }

        string LimitOrPlaceholder(string? value, int maximum) =>
            string.IsNullOrWhiteSpace(value) ? "-" : MapText(value, maximum);

        ArgumentNullException.ThrowIfNull(view);
        if (view.IssueDate is null || string.IsNullOrWhiteSpace(view.InvoiceId) || string.IsNullOrWhiteSpace(view.InvoiceCurrency) ||
            string.IsNullOrWhiteSpace(view.Framework) || view.TaxBreakdowns.Count == 0 ||
            view.Details.Count > 10_000 || view.TaxBreakdowns.Count > 10_000 || view.DocumentAdjustments is null || view.DocumentAdjustments.Count > 10_000)
            throw new InvalidDataException("Required reporting invoice fields are missing.");
        if (!FrenchPaymentReporting15Validator.ValidInvoiceId(view.InvoiceId))
            throw new InvalidDataException("The reporting invoice identifier is invalid (G1.05).");
        if (!FrenchTransactionReporting15Validator.IsSupportedReportingFramework(view.Framework))
            throw new InvalidDataException("The reporting invoice framework is not permitted (G1.02).");
        if (view.HasUnallocatedSourceHeaderData)
            throw new InvalidDataException("Source header adjustments or tax representative data must be allocated explicitly before reporting.");
        var vat = FrenchReporting15Mapping.SelectReportingVatAmount(view.InvoiceCurrency, view.VatAmount, view.AccountingCurrency, view.AccountingCurrencyVatAmount);
        decimal taxableTotal = 0m;
        decimal taxTotal = 0m;
        foreach (var tax in view.TaxBreakdowns)
        {
            if (tax is null) throw new InvalidDataException("A reporting tax breakdown is missing.");
            taxableTotal = checked(taxableTotal + tax.TaxableAmount);
            taxTotal = checked(taxTotal + tax.TaxAmount);
        }
        if (Math.Abs(checked(view.NetAmount - taxableTotal)) > 0.01m ||
            (view.InvoiceCurrency == "EUR" && Math.Abs(checked(vat - taxTotal)) > 0.01m))
            throw new InvalidDataException("The reporting tax breakdown totals do not match the invoice totals (G1.53).");
        var globalRebate = view.InvoiceType == "262";
        if (!FrenchTransactionReporting15Validator.IsSupportedInvoiceType(globalRebate ? "381" : view.InvoiceType))
            throw new InvalidDataException("The invoice type is not permitted in reporting (G1.01).");
        if (view.Framework is "B4" or "S4" or "M4" && view.InvoiceType is "386" or "500" or "503")
            throw new InvalidDataException("A final invoice framework cannot use an advance invoice type (G1.60).");
        if (globalRebate && (string.IsNullOrWhiteSpace(view.ContractReference) || view.BillingPeriodStart is null))
            throw new InvalidDataException("A global-rebate credit note requires a contract reference and billing-period start.");
        var rebate = globalRebate ? FrenchGlobalRebate15Mapping.Map(view.InvoiceType, view.ContractReference, view.BillingPeriodStart) : null;
        var referenceId = rebate?.PreviousInvoiceId ?? view.PreviousInvoiceId;
        var referenceDate = rebate?.PreviousInvoiceDate ?? view.PreviousInvoiceDate;
        var invoice = new XElement("Invoice",
            new XElement("ID", FrenchReporting15Mapping.MapInvoiceId(view.InvoiceId)), new XElement("IssueDate", Date(view.IssueDate.Value)),
            new XElement("TypeCode", rebate?.InvoiceType ?? view.InvoiceType), new XElement("CurrencyCode", view.InvoiceCurrency));
        if (view.DueDate is DateOnly due) invoice.Add(new XElement("DueDate", Date(due)));
        if (view.VatDueDateCode is not null) invoice.Add(new XElement("TaxDueDateTypeCode", FrenchReporting15Mapping.MapVatDueDateCode(view.VatDueDateCode, view.SourceSyntax)));
        foreach (var note in FrenchReporting15Mapping.MapNotes(view.Notes, includeOtherNotes: true, rejectTruncation: rejectTruncation))
        {
            var element = new XElement("IncludedNote");
            if (note.SubjectCode is not null) element.Add(new XElement("Subject", note.SubjectCode));
            element.Add(new XElement("Content", note.Content));
            invoice.Add(element);
        }
        invoice.Add(new XElement("BusinessProcess", new XElement("ID", view.Framework),
            new XElement("TypeID", string.IsNullOrWhiteSpace(view.ProfileId) ? "urn.cpro.gouv.fr:1p0:ereporting" : view.ProfileId)));
        if (view.AdditionalPreviousInvoiceReferences is null || view.AdditionalPreviousInvoiceReferences.Count > 9999)
            throw new InvalidDataException("Header prior references are invalid or excessive.");
        var headerReferences = new List<FrenchReportingPriorInvoice15>();
        if (referenceId is not null || referenceDate is not null) headerReferences.Add(new(referenceId, referenceDate));
        if (globalRebate && (view.PreviousInvoiceId is not null || view.PreviousInvoiceDate is not null) &&
            (view.PreviousInvoiceId != referenceId || view.PreviousInvoiceDate != referenceDate))
            headerReferences.Add(new(view.PreviousInvoiceId, view.PreviousInvoiceDate));
        foreach (var existing in view.AdditionalPreviousInvoiceReferences)
            if (!globalRebate || existing is null || existing.InvoiceId != referenceId || existing.IssueDate != referenceDate)
                headerReferences.Add(existing!);
        foreach (var item in headerReferences)
        {
            if (item is null || (item.InvoiceId is null && item.IssueDate is null) ||
                (item.InvoiceId is not null && !FrenchPaymentReporting15Validator.ValidInvoiceId(item.InvoiceId)))
                throw new InvalidDataException("A reporting reference identifier is invalid (G1.05).");
            var reference = new XElement("ReferencedDocument");
            if (item.InvoiceId is not null) reference.Add(new XElement("ID", globalRebate ? item.InvoiceId : FrenchReporting15Mapping.MapInvoiceId(item.InvoiceId)));
            if (item.IssueDate is DateOnly date) reference.Add(new XElement("IssueDate", Date(date)));
            invoice.Add(reference);
        }
        invoice.Add(Party("Seller", view.Seller), Party("Buyer", view.Buyer));
        if (view.SellerTaxRepresentative is { } representative)
        {
            if (string.IsNullOrWhiteSpace(representative.VatId) || string.IsNullOrWhiteSpace(representative.SchemeId))
                throw new InvalidDataException("The seller tax representative requires a VAT identifier and scheme.");
            invoice.Add(new XElement("SellerTaxRepresentative", new XElement("TaxRegistrationId",
                new XAttribute("schemeId", representative.SchemeId), representative.VatId)));
        }
        if (view.Delivery is FrenchReportingDelivery15 delivery)
        {
            if (!string.IsNullOrWhiteSpace(delivery.Name) || !string.IsNullOrWhiteSpace(delivery.LocationId) || !string.IsNullOrWhiteSpace(delivery.LocationScheme))
                throw new InvalidDataException("The reporting invoice delivery cannot represent the supplied name or location identifier.");
            var element = new XElement("Delivery");
            if (delivery.ActualDate is DateOnly actualDate) element.Add(new XElement("Date", Date(actualDate)));
            if (delivery.Street is not null || delivery.AdditionalStreet is not null || delivery.ThirdAddressLine is not null || delivery.City is not null || delivery.PostCode is not null || delivery.CountrySubdivision is not null || delivery.Country is not null)
            {
                var location = new XElement("Location");
                if (delivery.Street is not null || delivery.Country is not null) location.Add(new XElement("LineOne", LimitOrPlaceholder(delivery.Street, 255)));
                if (delivery.AdditionalStreet is not null) location.Add(new XElement("LineTwo", MapText(delivery.AdditionalStreet, 255)));
                if (delivery.ThirdAddressLine is not null) location.Add(new XElement("LineThree", MapText(delivery.ThirdAddressLine, 255)));
                if (delivery.City is not null || delivery.Country is not null) location.Add(new XElement("CityName", LimitOrPlaceholder(delivery.City, 255)));
                if (delivery.PostCode is not null || delivery.Country is not null) location.Add(new XElement("PostalZone", LimitOrPlaceholder(delivery.PostCode, 10)));
                if (delivery.CountrySubdivision is not null) location.Add(new XElement("CountrySubentity", MapText(delivery.CountrySubdivision, 255)));
                if (delivery.Country is not null) location.Add(new XElement("CountryId", FrenchReporting15Mapping.MapCountry(delivery.Country, delivery.PostCode)));
                element.Add(location);
            }
            if (element.HasElements) invoice.Add(element);
        }
        if (view.BillingPeriodStart is DateOnly start && view.BillingPeriodEnd is DateOnly end && start > end)
            throw new InvalidDataException("The reporting invoice period is inverted.");
        if (view.BillingPeriodStart is not null || view.BillingPeriodEnd is not null)
        {
            var period = new XElement("InvoicePeriod");
            if (view.BillingPeriodStart is DateOnly periodStart) period.Add(new XElement("StartDate", Date(periodStart)));
            if (view.BillingPeriodEnd is DateOnly periodEnd) period.Add(new XElement("EndDate", Date(periodEnd)));
            invoice.Add(period);
        }
        foreach (var adjustment in view.DocumentAdjustments)
        {
            if (adjustment is null || !FrenchTransactionReporting15Validator.IsReportingVatCategory(adjustment.TaxCategoryCode))
                throw new InvalidDataException("The document adjustment VAT category is invalid (G2.31).");
            if (!adjustment.IsCharge && adjustment.TaxCategoryCode != "O" && adjustment.TaxPercent is null)
                throw new InvalidDataException("A document allowance requires a VAT rate (G6.18).");
            var element = new XElement("AllowanceCharge", new XAttribute("ChargeIndicator", adjustment.IsCharge ? "true" : "false"),
                new XElement("Amount", Amount(adjustment.Amount)), new XElement("TaxCategoryCode", adjustment.TaxCategoryCode));
            var mappedRate = FrenchReporting15Mapping.MapVatRate(adjustment.TaxCategoryCode, adjustment.TaxPercent);
            if (mappedRate is decimal rate)
                element.Add(new XElement("TaxPercent", FrenchReporting15Mapping.MapReportingVatRate(adjustment.TaxCategoryCode, rate).ToString("0.##", CultureInfo.InvariantCulture)));
            invoice.Add(element);
        }
        invoice.Add(new XElement("MonetaryTotal", new XElement("TaxExclusiveAmount", Amount(view.NetAmount)),
            new XElement("TaxAmount", new XAttribute("CurrencyCode", "EUR"), Amount(vat))));
        foreach (var tax in view.TaxBreakdowns)
        {
            if (string.IsNullOrWhiteSpace(tax.CategoryCode)) throw new InvalidDataException("A reporting VAT category is required.");
            var taxReason = tax.ExemptionReason;
            string? groupPrefix = null;
            if (view.HasTaggedGroupTaxBreakdowns)
            {
                groupPrefix = "#" + view.InvoiceId + "#";
                if (taxReason is null || !taxReason.StartsWith(groupPrefix, StringComparison.Ordinal))
                    throw new InvalidDataException("A reporting VAT breakdown is not bound to its source group.");
                taxReason = taxReason[groupPrefix.Length..];
                if (string.IsNullOrWhiteSpace(taxReason)) taxReason = null;
            }
            var exemption = FrenchReporting15Mapping.MapVatExemption(tax.CategoryCode, tax.ExemptionCode, taxReason, view.VatExemptionDescriptions);
            var reportedReason = string.IsNullOrEmpty(exemption.Reason) ? null : MapText((groupPrefix ?? "") + exemption.Reason);
            if (exemption.Category == "E" && (string.IsNullOrWhiteSpace(exemption.Code) || reportedReason is null ||
                reportedReason.AsSpan(groupPrefix?.Length ?? 0).Trim().IsEmpty))
                throw new InvalidDataException("An exempt reporting tax category requires an exemption code and reason (G1.40).");
            if (!FrenchTransactionReporting15Validator.IsReportingVatCategory(exemption.Category))
                throw new InvalidDataException("The reporting VAT category is invalid (G2.31).");
            if (exemption.Category == "E" && string.IsNullOrWhiteSpace(view.Seller.VatId) &&
                string.IsNullOrWhiteSpace(view.SellerTaxRepresentative?.VatId))
                throw new InvalidDataException("An exempt breakdown requires the seller or tax representative VAT identifier (G1.102).");
            var rate = FrenchReporting15Mapping.MapReportingVatRate(exemption.Category, tax.Rate);
            // All permitted rates have at most two significant fractional digits. Normalize
            // decimal scale so 20.000000 is not emitted with more than five positions.
            var category = new XElement("TaxCategory", new XElement("Code", exemption.Category), new XElement("Percent", rate.ToString("0.##", CultureInfo.InvariantCulture)));
            if (reportedReason is not null) category.Add(new XElement("TaxExemptionReason", reportedReason));
            if (!string.IsNullOrEmpty(exemption.Code)) category.Add(new XElement("TaxExemptionReasonCode", exemption.Code));
            invoice.Add(new XElement("TaxSubTotal", new XElement("TaxableAmount", Amount(tax.TaxableAmount)),
                new XElement("TaxAmount", Amount(tax.TaxAmount)), category));
        }
        foreach (var detail in view.Details)
        {
            if (detail is null || detail.Quantity is null || string.IsNullOrWhiteSpace(detail.QuantityUnit) || string.IsNullOrWhiteSpace(detail.Description) ||
                detail.PriceBaseQuantity is <= 0m || detail.GrossPriceBaseQuantity is <= 0m ||
                (detail.PriceBaseUnit is not null && detail.PriceBaseUnit != detail.QuantityUnit) ||
                (detail.GrossPriceBaseUnit is not null && detail.GrossPriceBaseUnit != detail.QuantityUnit))
                throw new InvalidDataException("A reporting line has missing or unsupported fields.");
            if (!FitsNumber(detail.Quantity.Value, 4)) throw new InvalidDataException("The reporting line quantity exceeds its precision or length (G1.15).");
            var priceBase = detail.PriceBaseQuantity ?? 1m;
            var grossPriceBase = detail.GrossPriceBaseQuantity ?? priceBase;
            var line = new XElement("Line");
            if (detail.Notes is null || detail.Notes.Count > 10_000)
                throw new InvalidDataException("Invalid or excessive reporting line notes.");
            foreach (var note in detail.Notes)
            {
                if (note is null || note.Content is null || (note.SubjectCode is not null && note.SubjectCode.Length != 3))
                    throw new InvalidDataException("Invalid reporting line note.");
                var element = new XElement("Note");
                if (note.SubjectCode is not null) element.Add(new XElement("Code", note.SubjectCode));
                element.Add(new XElement("Comment", MapText(note.Content)));
                line.Add(element);
            }
            line.Add(new XElement("BilledQuantity", new XAttribute("UnitCode", detail.QuantityUnit), Number(detail.Quantity.Value)));
            if (detail.AdditionalPreviousInvoiceReferences is null || detail.AdditionalPreviousInvoiceReferences.Count != 0)
                throw new InvalidDataException("Flow 10.1 permits at most one prior invoice reference per line (TG-40).");
            if (detail.PreviousInvoiceId is not null || detail.PreviousInvoiceDate is not null)
            {
                if (detail.PreviousInvoiceId is not null && !FrenchPaymentReporting15Validator.ValidInvoiceId(detail.PreviousInvoiceId))
                    throw new InvalidDataException("The reporting line reference identifier is invalid (G1.05).");
                var previous = new XElement("ReferencedDocument");
                if (detail.PreviousInvoiceId is not null) previous.Add(new XElement("ID", FrenchReporting15Mapping.MapInvoiceId(detail.PreviousInvoiceId)));
                if (detail.PreviousInvoiceDate is DateOnly previousDate) previous.Add(new XElement("IssueDate", Date(previousDate)));
                line.Add(previous);
            }
            if (detail.Delivery is FrenchReportingDelivery15 lineDelivery)
            {
                // The reporting line-delivery location has no second or third address line.
                // Do not silently drop a value supplied by the source invoice.
                // MAP-11 excludes the global location identifier when the line
                // delivery country is supplied; otherwise it cannot be projected.
                if (string.IsNullOrWhiteSpace(lineDelivery.Country) &&
                    (!string.IsNullOrWhiteSpace(lineDelivery.LocationId) || !string.IsNullOrWhiteSpace(lineDelivery.LocationScheme)))
                    throw new InvalidDataException("A reporting line location identifier without a delivery country cannot be represented.");
                if (!string.IsNullOrWhiteSpace(lineDelivery.AdditionalStreet) || !string.IsNullOrWhiteSpace(lineDelivery.ThirdAddressLine) || lineDelivery.ActualDate is not null)
                    throw new InvalidDataException("The reporting line delivery cannot represent the supplied second or third address line or date.");
                var deliveryElement = new XElement("Delivery");
                if (!string.IsNullOrWhiteSpace(lineDelivery.Name))
                    deliveryElement.Add(new XElement("Name", MapText(lineDelivery.Name, 100)));
                if (lineDelivery.Street is not null || lineDelivery.AdditionalStreet is not null || lineDelivery.City is not null ||
                    lineDelivery.PostCode is not null || lineDelivery.CountrySubdivision is not null || lineDelivery.Country is not null)
                {
                    if (string.IsNullOrWhiteSpace(lineDelivery.Country))
                        throw new InvalidDataException("A reporting line delivery address requires a country.");
                    var location = new XElement("Location",
                        new XElement("LineOne", LimitOrPlaceholder(lineDelivery.Street, 255)),
                        new XElement("CityName", LimitOrPlaceholder(lineDelivery.City, 255)),
                        new XElement("PostalZone", LimitOrPlaceholder(lineDelivery.PostCode, 10)));
                    if (lineDelivery.CountrySubdivision is not null)
                        location.Add(new XElement("CountrySubentity", MapText(lineDelivery.CountrySubdivision, 255)));
                    location.Add(new XElement("CountryId", FrenchReporting15Mapping.MapCountry(lineDelivery.Country, lineDelivery.PostCode)));
                    deliveryElement.Add(location);
                }
                if (deliveryElement.HasElements) line.Add(deliveryElement);
            }
            if (detail.BillingPeriodStart is DateOnly lineStart && detail.BillingPeriodEnd is DateOnly lineEnd && lineStart > lineEnd)
                throw new InvalidDataException("The reporting line period is inverted.");
            if (detail.BillingPeriodStart is not null || detail.BillingPeriodEnd is not null)
            {
                var period = new XElement("InvoicePeriod");
                if (detail.BillingPeriodStart is DateOnly periodStart) period.Add(new XElement("StartDate", Date(periodStart)));
                if (detail.BillingPeriodEnd is DateOnly periodEnd) period.Add(new XElement("EndDate", Date(periodEnd)));
                line.Add(period);
            }
            foreach (var allowance in detail.LineAllowances)
                line.Add(new XElement("AllowanceCharge", new XAttribute("ChargeIndicator", "false"), new XElement("Amount", Amount(allowance))));
            foreach (var charge in detail.LineCharges)
                line.Add(new XElement("AllowanceCharge", new XAttribute("ChargeIndicator", "true"), new XElement("Amount", Amount(charge))));
            var netPrice = PerUnit(detail.UnitPrice, priceBase);
            var price = new XElement("Price", new XElement("PriceAmount", Number(netPrice)));
            var hasAdjustment = detail.Charges.Count != 0 || detail.Allowances.Count != 0;
            var adjustment = hasAdjustment ? PerUnit(FrenchReporting15Mapping.MapItemPriceAdjustment(detail.Allowances, detail.Charges), grossPriceBase) : 0m;
            // G1.55 relates gross, net and adjustment. When the source omits
            // gross, derive it from the two captured values in the same units.
            var grossPrice = detail.GrossUnitPrice is decimal sourceGross ? PerUnit(sourceGross, grossPriceBase) : checked(netPrice + adjustment);
            if (grossPrice < 0 || detail.UnitPrice < 0 || !FitsNumber(grossPrice, 6) || !FitsNumber(netPrice, 6))
                throw new InvalidDataException("The reporting unit price exceeds its permitted format (G1.16).");
            if (hasAdjustment)
            {
                if (!FitsNumber(adjustment, 6)) throw new InvalidDataException("The reporting unit-price adjustment exceeds its permitted format (G1.16).");
                if (Math.Abs(checked(grossPrice - adjustment - netPrice)) > 0.01m)
                    throw new InvalidDataException("The reporting price adjustment is inconsistent with gross and net unit prices (G1.55).");
                price.Add(new XElement("AllowanceChargeAmount", Number(adjustment)));
            }
            price.Add(new XElement("AllowanceChargeBaseAmount", Number(grossPrice)));
            line.Add(price, new XElement("Product", new XElement("Name", MapText(detail.Description, 255))));
            invoice.Add(line);
        }
        return invoice;
    }

    private static XElement Party(string name, FrenchReportingParty15 party)
    {
        if (string.IsNullOrWhiteSpace(party.Country))
            throw new InvalidDataException("A reporting party country is required.");
        if (party.SourceLegalIdentifierMissing && party.IdScheme is ("0002" or "0228" or "0229"))
            throw new InvalidDataException("The selected reporting scheme requires a source legal identifier.");
        var mappedIdentifier = FrenchReporting15Mapping.MapReportingPartyIdentifier(party.IdScheme, party.Id, party.VatId, party.Country, party.PostCode, party.Name);
        if (party.IdScheme is "0002" or "0223" && string.IsNullOrWhiteSpace(party.VatId))
            throw new InvalidDataException("A reporting party with this identifier scheme requires a VAT identifier (G2.33).");
        var result = new XElement(name, new XElement("CompanyId", new XAttribute("schemeId", party.IdScheme!), mappedIdentifier));
        if (!string.IsNullOrWhiteSpace(party.VatId)) result.Add(new XElement("TaxRegistrationId", new XAttribute("qualifyingId", "VAT"), party.VatId));
        if (!string.IsNullOrWhiteSpace(party.Country)) result.Add(new XElement("PostalAddress", new XElement("CountryId", FrenchReporting15Mapping.MapCountry(party.Country, party.PostCode))));
        return result;
    }

    private static string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static decimal PerUnit(decimal amount, decimal quantity)
    {
        var result = amount / quantity;
        // Decimal multiplication can round back to the original amount even
        // when division was inexact. Compare the scaled integers instead.
        static (System.Numerics.BigInteger Value, int Scale) Parts(decimal value)
        {
            var bits = decimal.GetBits(value);
            var integer = (System.Numerics.BigInteger)(uint)bits[0] |
                ((System.Numerics.BigInteger)(uint)bits[1] << 32) |
                ((System.Numerics.BigInteger)(uint)bits[2] << 64);
            if ((bits[3] & int.MinValue) != 0) integer = -integer;
            return (integer, (bits[3] >> 16) & 0x7f);
        }
        var a = Parts(amount);
        var q = Parts(quantity);
        var r = Parts(result);
        if (a.Value * System.Numerics.BigInteger.Pow(10, q.Scale + r.Scale) !=
            q.Value * r.Value * System.Numerics.BigInteger.Pow(10, a.Scale))
            throw new InvalidDataException("The price base cannot be converted without precision loss.");
        return result;
    }
    private static bool FitsNumber(decimal value, int fractionalDigits)
    {
        var text = value.ToString("0.############################", CultureInfo.InvariantCulture);
        var dot = text.IndexOf('.');
        return text.Length - (dot >= 0 ? 1 : 0) <= 19 && (dot < 0 || text.Length - dot - 1 <= fractionalDigits);
    }
    private static string Amount(decimal value) => FitsNumber(value, 2) ? value.ToString("0.############################", CultureInfo.InvariantCulture) : throw new InvalidDataException("Reporting amounts exceed their permitted precision or length (G1.14).");
}
