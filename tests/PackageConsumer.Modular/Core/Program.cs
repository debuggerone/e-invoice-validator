using EInvoice.Core;
using EInvoice.SDK.Invoices;

var formats = new InvoiceFormatRegistry([]);
if (formats.Formats.Count != 0 || typeof(InvoiceDocument).Assembly.GetName().Name != "EInvoice.Core") throw new InvalidOperationException();
