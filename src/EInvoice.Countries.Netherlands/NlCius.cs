// NPa SI-UBL 2.0 and NLCIUS CII use separate rules from BIS Billing.
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Countries.Netherlands;

public static class NlCius
{
    public const string Id = "urn:cen.eu:en16931:2017#compliant#urn:fdc:nen.nl:nlcius:v1.0";
    public const string Rules = "2026-11-27";
    public static InvoiceDocument Prepare(InvoiceDocument document, bool cii = false) => document with
    {
        CustomizationId = Id,
        ProcessId = null,
        Syntax = cii ? InvoiceSyntax.CrossIndustryInvoice :
            document.TypeCode == "381" ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice
    };
}
