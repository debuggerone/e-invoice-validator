// Generate resident legal-entity invoices, including explicit FACe routing and correction data.
using System.Xml.Linq;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Spain;

public sealed partial class Facturae
{
    private static XElement E(string name, params object?[] values) => new(name,values);
    private static XElement Amount(string name, decimal? amount) => E(name,E("TotalAmount",Money(amount)));
    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd",Inv);
    private static string Nif(InvoiceParty party)
    {
        var id = Required(party.VatId ?? party.CompanyId);
        return id.StartsWith("ES",StringComparison.Ordinal) ? id[2..] : id;
    }

    private static XElement Party(string name, InvoiceParty p, Dir3? offices = null)
    {
        Require(p.CountryCode == "ES","Use native XML for an overseas address.");
        XElement Address() => E("AddressInSpain",E("Address",Required(p.Street)),E("PostCode",Required(p.PostalCode)),
            E("Town",Required(p.City)),E("Province",Required(p.Region)),E("CountryCode","ESP"));
        XElement Office(string role, string code) => E("AdministrativeCentre",E("CentreCode",Required(code)),
            E("RoleTypeCode",role),Address());
        return E(name,E("TaxIdentification",E("PersonTypeCode","J"),E("ResidenceTypeCode","R"),E("TaxIdentificationNumber",Nif(p))),
            offices == null ? null : E("AdministrativeCentres",Office("01",offices.AccountingOffice),
                Office("02",offices.ManagingBody),Office("03",offices.ProcessingUnit)),
            E("LegalEntity",E("CorporateName",Required(p.Name)),p.TradingName == null ? null : E("TradeName",p.TradingName),Address()));
    }

    private static XElement Vat(decimal? rate, decimal? basis, decimal? tax) =>
        E("Tax",E("TaxTypeCode","01"),E("TaxRate",Money(rate)),Amount("TaxableBase",basis),Amount("TaxAmount",tax));

    private XElement Header(InvoiceDocument model)
    {
        var header = E("InvoiceHeader",E("InvoiceNumber",Required(model.Id)),E("InvoiceDocumentType","FC"));
        if (model.TypeCode == "380" && options.Correction == null)
        {
            header.Add(E("InvoiceClass","OO"));
            return header;
        }
        if (model.TypeCode != "384" || options.Correction is not { } c ||
            !reasons.TryGetValue(c.Reason,out var reason) || !methods.TryGetValue(c.Method,out var method))
            throw new InvalidDataException("A corrective invoice requires type 384, a reason, method and tax period.");
        header.Add(E("InvoiceClass","OR"),E("Corrective",E("InvoiceNumber",Required(model.ReferencedInvoiceId)),
            E("ReasonCode",c.Reason),E("ReasonDescription",reason),E("TaxPeriod",E("StartDate",Date(c.Start)),E("EndDate",Date(c.End))),
            E("CorrectionMethod",c.Method),E("CorrectionMethodDescription",method),
            model.ReferencedInvoiceDate is { } original ? E("InvoiceIssueDate",Date(original)) : null));
        return header;
    }

    protected override XDocument Generate(InvoiceDocument model)
    {
        Require(model.CurrencyCode == "EUR","Supply native exchange details for other currencies.");
        var totals = model.Totals!;
        Require(totals.TaxInclusiveAmount == totals.PayableAmount, "Supply native settlement details for adjusted balances.");
        var batch = E("Batch",E("BatchIdentifier",Nif(model.Seller!) + model.Id),E("InvoicesCount",1),
            Amount("TotalInvoicesAmount",totals.TaxInclusiveAmount),Amount("TotalOutstandingAmount",totals.PayableAmount),
            Amount("TotalExecutableAmount",totals.PayableAmount),E("InvoiceCurrencyCode","EUR"));
        var header = E("FileHeader",E("SchemaVersion","3.2.2"),E("Modality","I"),E("InvoiceIssuerType","EM"),batch);
        var parties = E("Parties",Party("SellerParty",model.Seller!),Party("BuyerParty",model.Buyer!,options.Offices));
        var lines = E("Items");
        foreach (var line in model.Lines)
        {
            Require(line.TaxCategoryCode is "S" or "Z" && line.TaxPercent != null && line.Quantity != null &&
                line.NetAmount != null && line.UnitPrice != null, "Supply VAT, quantity, unit price and line net.");
            var amount = line.NetAmount!.Value;
            var cost = line.Quantity!.Value * line.UnitPrice!.Value;
            var tax = Math.Round(amount * line.TaxPercent!.Value / 100,2,MidpointRounding.AwayFromZero);
            var item = E("InvoiceLine",E("SequenceNumber",Required(line.Id)),E("ItemDescription",Required(line.Description)),
                E("Quantity",line.Quantity),line.UnitCode != null && Units.TryGetValue(line.UnitCode,out var code) ?
                    E("UnitOfMeasure",code) : null,E("UnitPriceWithoutTax",line.UnitPrice),E("TotalCost",cost));
            foreach (bool charge in new[] { false,true })
            {
                var key = charge ? "Charge" : "Discount";
                var entries = line.Adjustments?.Where(a => a.IsCharge == charge).Select(a => E(key,
                    E(key + "Reason",Required(a.Reason)),a.Percent == null ? null : E(key + "Rate",a.Percent),
                    E(key + "Amount",a.Amount))).ToArray();
                if (entries is { Length: > 0 }) item.Add(E(charge ? "Charges" : "DiscountsAndRebates",entries));
            }
            item.Add(E("GrossAmount",amount),E("TaxesOutputs",Vat(line.TaxPercent,amount,tax)));
            lines.Add(item);
        }
        var invoice = E("Invoice",Header(model),E("InvoiceIssueData",E("IssueDate",Date(model.IssueDate!.Value)),
            model.DeliveryDate is { } delivery ? E("OperationDate",Date(delivery)) : null,
            E("InvoiceCurrencyCode","EUR"),E("TaxCurrencyCode","EUR"),E("LanguageName",options.Language)),
            E("TaxesOutputs",model.TaxSubtotals.Select(t => Vat(t.Percent,t.TaxableAmount,t.TaxAmount))),
            E("InvoiceTotals",E("TotalGrossAmount",Money(totals.LineExtensionAmount)),
                E("TotalGrossAmountBeforeTaxes",Money(totals.TaxExclusiveAmount)),E("TotalTaxOutputs",Money(totals.TaxAmount)),
                E("TotalTaxesWithheld","0.00"),E("InvoiceTotal",Money(totals.TaxInclusiveAmount)),
                E("TotalOutstandingAmount",Money(totals.PayableAmount)),E("TotalExecutableAmount",Money(totals.PayableAmount))),lines);
        if (model.Payment is { } p)
        {
            var method = p.MeansCode switch { "30" => "04", "10" => "01", "49" => "02",
                _ => throw new InvalidDataException("Unsupported payment method.") };
            invoice.Add(E("PaymentDetails",E("Installment",E("InstallmentDueDate",Date(model.DueDate ??
                throw new InvalidDataException("Missing installment date."))),E("InstallmentAmount",Money(totals.PayableAmount)),
                E("PaymentMeans",method),p.AccountId == null ? null : E(method == "02" ? "AccountToBeDebited" : "AccountToBeCredited",
                E("IBAN",p.AccountId),p.FinancialInstitutionId == null ? null : E("BIC",p.FinancialInstitutionId)))));
        }
        return new XDocument(EFact(header,parties,E("Invoices",invoice)));
    }

    private static XElement EFact(params XElement[] elements) => new(XName.Get("Facturae",Namespace),
        new XAttribute(XNamespace.Xmlns + "fe",Namespace),elements);
}
