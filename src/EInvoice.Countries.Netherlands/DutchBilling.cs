// Dutch legal registration numbers and Peppol addresses are independent fields.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Netherlands;

public sealed class DutchBilling() : PeppolCountry("NL")
{
    private static bool Registry(string? scheme, string? id) =>
        scheme == "0106" && Digits(id,8) || scheme == "0190" && Digits(id,20);

    public override bool SupportsEndpoint(string scheme, string value) =>
        Registry(scheme,value) || scheme == "0088" && Gln(value) ||
        scheme == "9944" && value.Length == 14 && value.StartsWith("NL",StringComparison.Ordinal) &&
        Digits(value[2..11],9) && value[11] == 'B' && Digits(value[12..],2);

    protected override void CheckDomestic(InvoiceParty party, bool seller)
    {
        if ((seller || party.CompanyId != null) && !Registry(party.CompanyScheme,party.CompanyId))
            throw new InvalidDataException("Expected an eight-digit KVK or twenty-digit OIN.");
    }
}
