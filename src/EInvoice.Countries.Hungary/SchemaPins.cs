// Runtime trust anchors for Hungarian NAV Online Számla 3.0. Original files are provisioned separately.
namespace EInvoice.Countries.Hungary;

internal static class SchemaPins
{
    public static readonly (string Name, string Sha256) common = ("common.xsd", "0ad7a99292d9b5c967d0cf1f37ceafd9945ac456b534963c7c72a6e7bb42971c");
    public static readonly (string Name, string Sha256) invoiceBase = ("invoiceBase.xsd", "49362a6ede64afcfeba1c5c3726f6216e3a8cd1dbad0c071b85811759ad4acc9");
    public static readonly (string Name, string Sha256) invoiceData = ("invoiceData.xsd", "e9053b21904c406adb8fce87cb83361f888247e6cd6409eac4aa651de7a86c1d");
}
