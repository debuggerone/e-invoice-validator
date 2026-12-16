// Map one Spanish invoice. Keep unrepresented batch, signature and routing metadata in the loss report.
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Spain;

public sealed partial class Facturae
{
    protected override InvoiceDocument Project(XElement root, Fields f)
    {
        var invoices = root.Element("Invoices")!.Elements("Invoice").ToArray();
        Require(invoices.Length == 1,"Use ReadNative for Facturae batches.");
        var doc = invoices[0];
        var header = doc.Element("InvoiceHeader")!;
        var correction = header.Element("Corrective");
        var type = f.Get(header,"InvoiceClass") switch
        {
            "OO" => "380", "OR" => "384", _ => throw new InvalidDataException("Use native XML for copies and summaries.")
        };
        var issue = doc.Element("InvoiceIssueData")!;
        var totals = doc.Element("InvoiceTotals")!;
        InvoiceParty PartyData(string key)
        {
            var node = root.Element("Parties")!.Element(key)!;
            var id = node.Element("TaxIdentification")!;
            var company = node.Element("LegalEntity") ?? throw new InvalidDataException("Use native XML for individuals.");
            var address = company.Element("AddressInSpain") ?? throw new InvalidDataException("Use native XML for overseas addresses.");
            return new InvoiceParty(f.Get(company,"CorporateName"),VatId:"ES" + f.Get(id,"TaxIdentificationNumber"),
                CountryCode:"ES",Street:f.Get(address,"Address"),City:f.Get(address,"Town"),PostalCode:f.Get(address,"PostCode"),
                Region:f.Get(address,"Province"),TradingName:f.Get(company,"TradeName"));
        }
        var lines = doc.Element("Items")!.Elements("InvoiceLine").Select(line =>
        {
            var vat = line.Element("TaxesOutputs")!.Elements("Tax").First();
            Require((string?)vat.Element("TaxTypeCode") == "01","Use native XML for non-IVA lines.");
            var rate = f.Number(vat,"TaxRate");
            var unit = Units.FirstOrDefault(x => x.Value == (string?)line.Element("UnitOfMeasure")).Key;
            if (unit != null) f.Mark(line.Element("UnitOfMeasure"));
            var adjustments = line.Elements().Where(e => e.Name == "Charges" || e.Name == "DiscountsAndRebates")
                .SelectMany(e => e.Elements()).Select(a =>
                {
                    var prefix = a.Name.LocalName;
                    return new InvoiceAdjustment(prefix == "Charge",f.Number(a,prefix+"Amount"),null,
                        f.Number(a,prefix+"Rate"),null,f.Get(a,prefix+"Reason"),null,null,null);
                }).ToArray();
            return new InvoiceLine(f.Get(line,"SequenceNumber"),f.Get(line,"ItemDescription"),f.Number(line,"Quantity"),
                unit,f.Number(line,"UnitPriceWithoutTax"),f.Number(line,"GrossAmount"),rate == 0 ? "Z" : "S",rate,"VAT",
                adjustments.Length == 0 ? null : adjustments);
        }).ToArray();
        var taxes = doc.Element("TaxesOutputs")!.Elements("Tax").Select(t =>
        {
            Require((string?)t.Element("TaxTypeCode") == "01","Use native XML for non-IVA taxes.");
            var rate = f.Number(t,"TaxRate");
            return new InvoiceTaxSubtotal(rate == 0 ? "Z" : "S",rate,f.Number(t.Element("TaxableBase"),"TotalAmount"),
                f.Number(t.Element("TaxAmount"),"TotalAmount") ?? 0,"VAT");
        }).ToArray();
        var installment = doc.Element("PaymentDetails")?.Element("Installment");
        var account = installment?.Element("AccountToBeCredited") ?? installment?.Element("AccountToBeDebited");
        var means = ((string?)installment?.Element("PaymentMeans")) switch
            { "04" => "30", "01" => "10", "02" => "49", _ => null };
        if (means != null) f.Mark(installment!.Element("PaymentMeans"));
        return new InvoiceDocument
        {
            Syntax = InvoiceSyntax.UblInvoice, TypeCode = type, Id = f.Get(header,"InvoiceNumber"),
            IssueDate = f.Date(issue,"IssueDate"), DeliveryDate = f.Date(issue,"OperationDate"),
            CurrencyCode = f.Get(issue,"InvoiceCurrencyCode"), Seller = PartyData("SellerParty"), Buyer = PartyData("BuyerParty"),
            ReferencedInvoiceId = f.Get(correction,"InvoiceNumber"), ReferencedInvoiceDate = f.Date(correction,"InvoiceIssueDate"),
            Lines = lines, TaxSubtotals = taxes, DueDate = f.Date(installment,"InstallmentDueDate"),
            Payment = means == null ? null : new InvoicePayment(means,f.Get(account,"IBAN"),f.Get(account,"BIC")),
            Totals = new(f.Number(totals,"TotalGrossAmount"),f.Number(totals,"TotalGrossAmountBeforeTaxes"),
                f.Number(totals,"TotalTaxOutputs"),f.Number(totals,"InvoiceTotal"),f.Number(totals,"TotalGeneralDiscounts"),
                f.Number(totals,"TotalGeneralSurcharges"),f.Number(totals,"TotalPaymentsOnAccount"),null,f.Number(totals,"TotalExecutableAmount"))
        };
    }
}
