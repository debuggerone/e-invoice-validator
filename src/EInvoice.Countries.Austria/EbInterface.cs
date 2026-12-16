// AUSTRIAPRO ebInterface 6.1. Preserve the native tree when ERP JSON cannot express a field.
using System.Xml.Linq;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Austria;

public sealed class EbInterface(string directory) : NationalInvoice
{
    private static readonly XNamespace N = "http://www.ebinterface.at/schema/6p1/";
    private readonly NationalXml schema = new(directory, ("ebinterface61.xsd",
        "8c736ca0953c5b0128210bc75dfa1b8b96e9743e856b5d339eaf825c137fab7c"));
    public override string Id => N.NamespaceName;

    protected override void Check(XDocument xml)
    {
        Require(xml.Root?.Name == N + "Invoice", "Expected ebInterface 6.1 Invoice.");
        schema.Validate(xml);
        var r = xml.Root!;
        decimal Amount(string field) => (decimal?)r.Element(N + field) ?? 0;
        Require(Amount("TotalGrossAmount") - Amount("PrepaidAmount") + Amount("RoundingAmount") ==
            Amount("PayableAmount"), "AT-PAYABLE");
        var tax = r.Element(N + "Tax")!;
        var items = tax.Elements(N + "TaxItem").ToArray();
        if (items.Length == 0 || tax.Element(N + "OtherTax") != null || items.Any(i => i.Element(N+"TaxAmount") == null)) return;
        var basis = items.Sum(i => (decimal)i.Element(N+"TaxableAmount")!);
        Require(basis + items.Sum(i => (decimal)i.Element(N+"TaxAmount")!) == Amount("TotalGrossAmount"), "AT-GROSS");
        if (r.Element(N+"ReductionAndSurchargeDetails") == null && !r.Descendants(N+"BelowTheLineItem").Any())
            Require(r.Element(N+"Details")!.Descendants(N+"LineItemAmount").Sum(i => (decimal)i) == basis, "AT-NET");
    }

    private static XElement E(string key, params object?[] values) => new(N + key, values);
    private static XElement? Optional(string key, object? value) => value == null ? null : E(key,value);
    private static XElement Party(string name, InvoiceParty p, string? order, string? supplier)
        => E(name, E("VATIdentificationNumber",Required(p.VatId)),
            order == null ? null : E("OrderReference",E("OrderID",order)),
            E("Address", E("Name",Required(p.Name)),Optional("Street",p.Street),E("Town",Required(p.City)),
                E("ZIP",Required(p.PostalCode)),E("Country",new XAttribute("CountryCode",Required(p.CountryCode)),p.CountryCode),
                Optional("Email",p.ContactEmail)),
            Optional("InvoiceRecipientsBillerID",supplier));

    private static XElement Tax(string? category, decimal? rate, decimal? basis, decimal? amount) =>
        E("TaxItem", E("TaxableAmount",Money(basis)),
            E("TaxPercent",new XAttribute("TaxCategoryCode",Required(category)),rate ?? throw new InvalidDataException("Missing rate.")),
            Optional("TaxAmount",amount));

    private static XElement Line(InvoiceLine line, string? order)
    {
        Require(line.Adjustments is not { Count: > 0 } && line.PriceBaseQuantity is not <= 0 &&
            line.Quantity != null && line.UnitPrice != null && line.NetAmount ==
                decimal.Round(line.Quantity.Value * line.UnitPrice.Value / (line.PriceBaseQuantity ?? 1),2,MidpointRounding.AwayFromZero),
            "AT-LINE");
        return E("ListLineItem",Optional("PositionNumber",line.Id),E("Description",Required(line.Description)),
            E("Quantity",new XAttribute("Unit",Required(line.UnitCode)),line.Quantity),
            E("UnitPrice",line.PriceBaseQuantity is decimal b ? new XAttribute("BaseQuantity",b) : null,line.UnitPrice),
            line.PurchaseOrderLineId == null ? null : E("InvoiceRecipientsOrderReference",E("OrderID",Required(order)),
                E("OrderPositionNumber",line.PurchaseOrderLineId)),
            Tax(line.TaxCategoryCode,line.TaxPercent,line.NetAmount,null),E("LineItemAmount",Money(line.NetAmount)));
    }

    protected override XDocument Generate(InvoiceDocument d)
    {
        var t = d.Totals!;
        Require(d.TypeCode is "380" or "381", "Expected invoice or credit memo.");
        return new XDocument(E("Invoice",new XAttribute("GeneratingSystem","EInvoice"),
            new XAttribute("DocumentType",d.TypeCode == "381" ? "CreditMemo" : "Invoice"),
            new XAttribute("InvoiceCurrency",Required(d.CurrencyCode)), E("InvoiceNumber",Required(d.Id)),
            E("InvoiceDate",d.IssueDate!.Value.ToString("yyyy-MM-dd",Inv)),
            d.ReferencedInvoiceId == null ? null : E("RelatedDocument",E("InvoiceNumber",d.ReferencedInvoiceId),
                Optional("InvoiceDate",d.ReferencedInvoiceDate?.ToString("yyyy-MM-dd",Inv))),
            d.DeliveryDate == null ? null : E("Delivery",E("Date",d.DeliveryDate.Value.ToString("yyyy-MM-dd",Inv))),
            Party("Biller",d.Seller!,d.SalesOrderReference,d.Seller!.PartyLocalId),
            Party("InvoiceRecipient",d.Buyer!,d.PurchaseOrderReference,null),
            E("Details",E("ItemList",d.Lines.Select(l => Line(l,d.PurchaseOrderReference)))),
            E("Tax",d.TaxSubtotals.Select(i => Tax(i.CategoryCode,i.Percent,i.TaxableAmount,i.TaxAmount))),
            E("TotalGrossAmount",Money(t.TaxInclusiveAmount)),Optional("PrepaidAmount",t.PrepaidAmount),
            Optional("RoundingAmount",t.PayableRoundingAmount),E("PayableAmount",Money(t.PayableAmount)),
            d.Payment == null ? null : E("PaymentMethod",E("UniversalBankTransaction",
                E("BeneficiaryAccount",Optional("BIC",d.Payment.FinancialInstitutionId),E("IBAN",Required(d.Payment.AccountId)),
                    Optional("BankAccountOwner",d.PaymentAccountName)),Optional("PaymentReference",d.PaymentReference))),
            d.DueDate == null && d.PaymentTerms == null ? null : E("PaymentConditions",
                Optional("DueDate",d.DueDate?.ToString("yyyy-MM-dd",Inv)),Optional("Comment",d.PaymentTerms))));
    }

    protected override InvoiceDocument Project(XElement r, Fields f)
    {
        string? Attr(XElement? node,string key)
        {
            var a = node?.Attribute(key);
            f.Mark(a);
            return a?.Value;
        }
        InvoiceParty PartyFrom(XElement node)
        {
            var a = node.Element(N+"Address");
            var code = Attr(a?.Element(N+"Country"),"CountryCode");
            if (a?.Element(N+"Country")?.Value == code) f.Mark(a?.Element(N+"Country"));
            return new(f.Get(a,N+"Name"),VatId:f.Get(node,N+"VATIdentificationNumber"),CountryCode:code,
                Street:f.Get(a,N+"Street"),City:f.Get(a,N+"Town"),PostalCode:f.Get(a,N+"ZIP"),
                ContactEmail:f.Get(a,N+"Email"),PartyLocalId:f.Get(node,N+"InvoiceRecipientsBillerID"));
        }
        InvoiceLine LineFrom(XElement l)
        {
            var tax = l.Element(N+"TaxItem")!;
            var net = f.Number(l,N+"LineItemAmount");
            if ((decimal?)tax.Element(N+"TaxableAmount") == net) f.Mark(tax.Element(N+"TaxableAmount"));
            var order = l.Element(N+"InvoiceRecipientsOrderReference");
            if (order?.Element(N+"OrderID")?.Value == r.Element(N+"InvoiceRecipient")?.Element(N+"OrderReference")?.Element(N+"OrderID")?.Value)
                f.Mark(order?.Element(N+"OrderID"));
            return new(f.Get(l,N+"PositionNumber"),f.Get(l,N+"Description"),f.Number(l,N+"Quantity"),
                Attr(l.Element(N+"Quantity"),"Unit"),f.Number(l,N+"UnitPrice"),net,
                Attr(tax.Element(N+"TaxPercent"),"TaxCategoryCode"),f.Number(tax,N+"TaxPercent"),"VAT",
                PriceBaseQuantity:Attr(l.Element(N+"UnitPrice"),"BaseQuantity") is string b ? decimal.Parse(b,Inv) : null,
                PurchaseOrderLineId:f.Get(order,N+"OrderPositionNumber"));
        }
        var seller = r.Element(N+"Biller")!;
        var buyer = r.Element(N+"InvoiceRecipient")!;
        var previous = r.Element(N+"RelatedDocument");
        var transfer = r.Element(N+"PaymentMethod")?.Element(N+"UniversalBankTransaction");
        var account = transfer?.Element(N+"BeneficiaryAccount");
        var conditions = r.Element(N+"PaymentConditions");
        var lines = r.Element(N+"Details")!.Elements(N+"ItemList").SelectMany(x => x.Elements(N+"ListLineItem")).Select(LineFrom).ToArray();
        var taxes = r.Element(N+"Tax")!.Elements(N+"TaxItem").Select(i => new InvoiceTaxSubtotal(
            Attr(i.Element(N+"TaxPercent"),"TaxCategoryCode"),f.Number(i,N+"TaxPercent"),
            f.Number(i,N+"TaxableAmount"),f.Number(i,N+"TaxAmount"),"VAT")).ToArray();
        if (r.Attribute("GeneratingSystem")?.Value == "EInvoice") f.Mark(r.Attribute("GeneratingSystem"));
        var credit = Attr(r,"DocumentType") switch
        {
            "Invoice" => false, "CreditMemo" => true, _ => throw new InvalidDataException("Use native XML for this document type.")
        };
        return new InvoiceDocument
        {
            Id = f.Get(r,N+"InvoiceNumber"), IssueDate = f.Date(r,N+"InvoiceDate"), CurrencyCode = Attr(r,"InvoiceCurrency"),
            TypeCode = credit ? "381" : "380", Syntax = credit ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice,
            ReferencedInvoiceId = f.Get(previous,N+"InvoiceNumber"), ReferencedInvoiceDate = f.Date(previous,N+"InvoiceDate"),
            DeliveryDate = f.Date(r.Element(N+"Delivery"),N+"Date"), Seller = PartyFrom(seller), Buyer = PartyFrom(buyer),
            SalesOrderReference = f.Get(seller.Element(N+"OrderReference"),N+"OrderID"),
            PurchaseOrderReference = f.Get(buyer.Element(N+"OrderReference"),N+"OrderID"),
            Payment = account == null ? null : new("30",f.Get(account,N+"IBAN"),f.Get(account,N+"BIC")),
            PaymentAccountName = f.Get(account,N+"BankAccountOwner"), PaymentReference = f.Get(transfer,N+"PaymentReference"),
            DueDate = f.Date(conditions,N+"DueDate"), PaymentTerms = f.Get(conditions,N+"Comment"),
            Lines = lines, TaxSubtotals = taxes, Totals = new(lines.Sum(l => l.NetAmount), taxes.Sum(i => i.TaxableAmount),
                taxes.Any(i => i.TaxAmount == null) ? null : taxes.Sum(i => i.TaxAmount),f.Number(r,N+"TotalGrossAmount"),
                null,null,f.Number(r,N+"PrepaidAmount"),f.Number(r,N+"RoundingAmount"),f.Number(r,N+"PayableAmount"))
        };
    }
}
