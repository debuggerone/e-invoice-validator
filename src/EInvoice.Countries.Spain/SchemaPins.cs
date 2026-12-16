// SHA-256 trust anchors for the Spanish ministry schema and XML Signature dependency.
namespace EInvoice.Countries.Spain;

internal static class SchemaPins
{
    public static readonly (string Name, string Sha256) dsig = ("dsig.xsd", "35cf8197da812c85e40d57891b35c94187569ed474a2dac813ce5090dafcd35c");
    public static readonly (string Name, string Sha256) facturae = ("facturae.xsd", "b4bbcd587f5fb0a8a906336cca09b0a40d06ffaa78c6a62f6e438c4e6ea86e07");
}
