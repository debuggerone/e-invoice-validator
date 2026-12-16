// Runtime trust anchors for Italian FatturaPA FPA12 and FPR12. Original files are provisioned separately.
namespace EInvoice.SdI;

internal static class SchemaPins
{
    public static readonly (string Name, string Sha256) dsig = ("dsig.xsd", "35cf8197da812c85e40d57891b35c94187569ed474a2dac813ce5090dafcd35c");
    public static readonly (string Name, string Sha256) messages = ("messages.xsd", "6885c70b10593a42a1278fd4bb90386fa47b6c62a8557b80c71a1a0bf215ea6d");
    public static readonly (string Name, string Sha256) tx = ("tx.xsd", "d9c6bbdabf73aa5a1df8a5d3fde3c0030e742c59c71b2f180330806d20c6d685");
}
