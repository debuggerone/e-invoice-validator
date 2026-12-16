// Runtime trust anchors for Hungarian NAV Online Számla 3.0. Original files are provisioned separately.
namespace EInvoice.NAV;

internal static class SchemaPins
{
    public static readonly (string Name, string Sha256) common = ("common.xsd", "0ad7a99292d9b5c967d0cf1f37ceafd9945ac456b534963c7c72a6e7bb42971c");
    public static readonly (string Name, string Sha256) invoiceBase = ("invoiceBase.xsd", "49362a6ede64afcfeba1c5c3726f6216e3a8cd1dbad0c071b85811759ad4acc9");
    public static readonly (string Name, string Sha256) invoiceApi = ("invoiceApi.xsd", "268c923298fea89832699c509d57fbe3b28d1b2956322294cffc9840dd78e656");
}
