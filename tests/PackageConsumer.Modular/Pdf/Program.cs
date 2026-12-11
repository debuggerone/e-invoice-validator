using EInvoice.SDK.Hybrid;
if (typeof(HybridInvoiceReader).Assembly.GetName().Name != "EInvoice.Pdf") throw new InvalidOperationException();
