using EInvoice.Core;
using EInvoice.Validation;
if (new XmlInvoiceFormatAdapter("ubl", InvoiceSyntax.UblInvoice).Id != "ubl") throw new InvalidOperationException();
