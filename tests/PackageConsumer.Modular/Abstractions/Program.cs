using EInvoice.Validation;
if (new XmlInputLimits().MaxBytes <= 0) throw new InvalidOperationException();
