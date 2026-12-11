using EInvoice.SDK.France;

if (!FrenchLifecycleStatusCatalog.TryResolve(FrenchStatusSubject.Invoice, "210", out _))
    throw new InvalidOperationException();
