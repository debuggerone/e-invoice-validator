// Danish CVR and GS1 GLN addresses for the Peppol BIS channel.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Denmark;

public sealed class DanishBilling() : PeppolCountry("DK")
{
    private static bool Cvr(string? id) => Digits(id,8) ||
        id?.StartsWith("DK",StringComparison.Ordinal) == true && Digits(id[2..],8);

    public override bool SupportsEndpoint(string scheme, string value) =>
        scheme == "0184" && Cvr(value) || scheme == "0088" && Gln(value);

    protected override void CheckDomestic(InvoiceParty party, bool seller)
    {
        if ((seller || party.CompanyId != null) && (party.CompanyScheme != "0184" || !Cvr(party.CompanyId)))
            throw new InvalidDataException("Expected a CVR legal identifier under scheme 0184.");
    }
}
