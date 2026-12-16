// OIOUBL 2.1 NES profile 5 domestic orders. This profile uses a different VAT vocabulary from BIS.
using System.Xml.Linq;
using EInvoice.Erp;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Denmark;

public static class OioUbl
{
    public const string Id = "OIOUBL-2.1";
    public const string Process = "urn:www.nesubl.eu:profiles:profile5:ver2.0";
    public const string Rules = "1.17.2";
    private static readonly XNamespace C = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace A = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static XElement Basic(string name, object? value, params XAttribute[] attributes) =>
        new(C+name,attributes,value ?? throw new InvalidDataException("Missing " + name));
    private static XElement Group(string name, params object?[] items) => new(A+name,items);
    private static XElement Amount(string name, decimal? value)
    {
        if (value is not decimal number || name != "PriceAmount" && decimal.Round(number,2) != number)
            throw new InvalidDataException("Invalid monetary amount.");
        return Basic(name,number.ToString(name == "PriceAmount" ? "0.00##########################" : "0.00",
            System.Globalization.CultureInfo.InvariantCulture),new XAttribute("currencyID","DKK"));
    }
    private static XElement Code(string name,string code,string list) => Basic(name,code,
        new XAttribute("listAgencyID","320"),new XAttribute("listID","urn:oioubl:codelist:"+list+"-1.1"));
    private static XElement Identifier(string name,string code,string scheme) => Basic(name,code,
        new XAttribute("schemeAgencyID","320"),new XAttribute("schemeID","urn:oioubl:id:"+scheme));
    private static XElement Vat() => Group("TaxScheme",Identifier("ID","63","taxschemeid-1.1"),Basic("Name","Moms"));
    private static XElement Tax(decimal? net,decimal? tax) => Group("TaxTotal",Amount("TaxAmount",tax),
        Group("TaxSubtotal",Amount("TaxableAmount",net),Amount("TaxAmount",tax),
            Group("TaxCategory",Identifier("ID","StandardRated","taxcategoryid-1.1"),Basic("Percent",25),Vat())));

    private static XElement Party(InvoiceParty p, bool seller, string? contact, string house)
    {
        if (p.CountryCode != "DK" || p.EndpointScheme != "0184" || p.EndpointId == null ||
            !new DanishBilling().SupportsEndpoint("0184",p.EndpointId))
            throw new InvalidDataException("A domestic CVR endpoint is required.");
        var cvr = p.EndpointId.Length == 8 ? "DK" + p.EndpointId : p.EndpointId;
        if (seller && p.VatId != cvr) throw new InvalidDataException("This profile requires a matching seller VAT ID.");
        return Group(seller ? "AccountingSupplierParty" : "AccountingCustomerParty",
            Group("Party",Basic("EndpointID",cvr,new XAttribute("schemeID","DK:CVR")),
                Group("PartyIdentification",Basic("ID",cvr,new XAttribute("schemeID","DK:CVR"))),
                Group("PartyName",Basic("Name",p.Name)),
                Group("PostalAddress",Code("AddressFormatCode","StructuredDK","addressformatcode"),
                    Basic("StreetName",p.Street),Basic("BuildingNumber",house),Basic("CityName",p.City),Basic("PostalZone",p.PostalCode),
                    Group("Country",Basic("IdentificationCode","DK"))),
                seller ? Group("PartyTaxScheme",Basic("CompanyID",p.VatId,new XAttribute("schemeID","DK:SE")),Vat()) : null,
                Group("PartyLegalEntity",Basic("RegistrationName",p.Name),Basic("CompanyID",cvr,new XAttribute("schemeID","DK:CVR"))),
                seller ? null : Group("Contact",Basic("ID",contact))));
    }

    private static XElement Line(InvoiceLine line, bool credit)
    {
        if (line.Quantity is not > 0 || line.UnitPrice is not >= 0 || line.NetAmount is not decimal net ||
            decimal.Round(line.Quantity.Value * line.UnitPrice.Value,2,MidpointRounding.AwayFromZero) != net ||
            line.TaxCategoryCode != "S" || line.TaxPercent != 25 || line.TaxSchemeCode != "VAT")
            throw new InvalidDataException("Expected unadjusted standard-rate Danish lines.");
        return Group(credit ? "CreditNoteLine" : "InvoiceLine",Basic("ID",line.Id),
            Basic(credit ? "CreditedQuantity" : "InvoicedQuantity",line.Quantity,new XAttribute("unitCode",line.UnitCode!)),
            Amount("LineExtensionAmount",net),Tax(net,decimal.Round(net/4,2,MidpointRounding.AwayFromZero)),
            Group("Item",Basic("Description",line.Description),Basic("Name",line.Description)),
            Group("Price",Amount("PriceAmount",line.UnitPrice),Basic("BaseQuantity",1,new XAttribute("unitCode",line.UnitCode!))));
    }

    public static async Task<(Result Validation, byte[]? Xml)> IssueAsync(InvoiceDocument d, string sellerHouse, string buyerHouse,
        Func<byte[],CancellationToken,Task<Result>> validate, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sellerHouse);
        ArgumentException.ThrowIfNullOrWhiteSpace(buyerHouse);
        bool credit = d.TypeCode == "381";
        if (d.TypeCode is not ("380" or "381") || d.CurrencyCode != "DKK" || d.Seller == null || d.Buyer == null ||
            d.Lines.Count == 0 || d.TaxSubtotals.Count != 1 || d.Totals is not { } totals ||
            !credit && d.Payment?.MeansCode != "42") throw new InvalidDataException("Expected a Danish DKK order.");
        var net = d.Lines.Sum(l => l.NetAmount ?? throw new InvalidDataException("Missing line net."));
        var tax = decimal.Round(net/4,2,MidpointRounding.AwayFromZero);
        static InvoiceParty Fields(InvoiceParty p,bool seller) => new(p.Name,p.EndpointId,p.EndpointScheme,
            seller ? p.VatId : null,p.CountryCode,p.Street,City:p.City,PostalCode:p.PostalCode);
        var represented = new InvoiceDocument
        {
            Syntax=d.Syntax,TypeCode=d.TypeCode,Id=d.Id,IssueDate=d.IssueDate,CurrencyCode=d.CurrencyCode,
            Seller=Fields(d.Seller,true),Buyer=Fields(d.Buyer,false),BuyerReference=d.BuyerReference,
            PurchaseOrderReference=d.PurchaseOrderReference,ReferencedInvoiceId=credit ? d.ReferencedInvoiceId : null,
            Note=credit ? d.Note : null,DueDate=credit ? null : d.DueDate,Payment=credit ? null : d.Payment,
            Lines=d.Lines.Select(l=>new InvoiceLine(l.Id,l.Description,l.Quantity,l.UnitCode,l.UnitPrice,l.NetAmount,"S",25,"VAT")).ToArray(),
            TaxSubtotals=[new("S",25,net,tax,"VAT")],Totals=new(net,net,tax,net+tax,null,null,null,null,net+tax)
        };
        var losses = InvoiceConverter.CompareModel(d,represented);
        if (losses.Any()) throw new InvalidDataException("Unsupported OIOUBL fields or totals: "+string.Join(", ",losses));
        var kind = credit ? "CreditNote" : "Invoice";
        XNamespace ns = "urn:oasis:names:specification:ubl:schema:xsd:"+kind+"-2";
        var root = new XElement(ns+kind,new XAttribute(XNamespace.Xmlns+"cac",A),new XAttribute(XNamespace.Xmlns+"cbc",C),
            Basic("UBLVersionID","2.1"),Basic("CustomizationID",Id),Identifier("ProfileID",Process,"profileid-1.2"),
            Basic("ID",d.Id),Basic("IssueDate",d.IssueDate?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)),
            credit ? null : Code("InvoiceTypeCode","380","invoicetypecode"), Basic("DocumentCurrencyCode","DKK"),
            credit ? Group("DiscrepancyResponse",Basic("ReferenceID",d.ReferencedInvoiceId),Basic("Description",d.Note)) : null,
            Group("OrderReference",Basic("ID",d.PurchaseOrderReference)),
            credit ? Group("BillingReference",Group("InvoiceDocumentReference",Basic("ID",d.ReferencedInvoiceId))) : null,
            Party(d.Seller,true,null,sellerHouse),Party(d.Buyer,false,d.BuyerReference,buyerHouse),
            credit ? null : Group("PaymentMeans",Basic("ID","1"),Basic("PaymentMeansCode","42"),
                Basic("PaymentDueDate",d.DueDate?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)),
                Code("PaymentChannelCode","DK:BANK","paymentchannelcode"),
                Group("PayeeFinancialAccount",Basic("ID",d.Payment!.AccountId),Basic("PaymentNote",d.Id),
                    Group("FinancialInstitutionBranch",Basic("ID",d.Payment.FinancialInstitutionId)))),
            Tax(net,tax),
            // OIOUBL F-INV127 defines TaxExclusiveAmount as the sum of tax amounts.
            Group("LegalMonetaryTotal",Amount("LineExtensionAmount",net),Amount("TaxExclusiveAmount",tax),
                Amount("TaxInclusiveAmount",net+tax),Amount("PayableAmount",totals.PayableAmount)),
            d.Lines.Select(l => Line(l,credit)));
        var xml = NationalXml.Serialize(new XDocument(root));
        var verdict = await validate(xml,ct);
        return (verdict,verdict.IsValid ? xml : null);
    }
}
