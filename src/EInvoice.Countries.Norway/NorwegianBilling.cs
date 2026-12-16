// EHF Billing 3.0 uses BIS Billing with Norwegian organisation identifiers.
using EInvoice.Erp;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Norway;

public sealed class NorwegianBilling() : PeppolCountry("NO")
{
    private static bool Organisation(string id)
    {
        ReadOnlySpan<int> weights = [3,2,7,6,5,4,3,2,1];
        if (!Digits(id,9) || id == "000000000") return false;
        int sum = 0;
        for (int i = 0; i < id.Length; i++) sum += weights[i] * (id[i] - '0');
        return sum % 11 == 0;
    }

    public override bool SupportsEndpoint(string scheme, string value) =>
        scheme == "0192" && Organisation(value) || scheme == "0088" && Gln(value);

    protected override void CheckDomestic(InvoiceParty party, bool seller)
    {
        if (seller && party.VatId is { } vat && vat.StartsWith("NO",StringComparison.Ordinal) &&
            (vat.Length != 14 || !vat.EndsWith("MVA",StringComparison.Ordinal) || !Organisation(vat[2..11])))
            throw new InvalidDataException("Expected NO, nine organisation digits and MVA.");
    }
}
