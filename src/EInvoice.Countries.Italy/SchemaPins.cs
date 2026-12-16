// Runtime trust anchors for Italian FatturaPA FPA12 and FPR12. Original files are provisioned separately.
namespace EInvoice.Countries.Italy;

internal static class SchemaPins
{
    public static readonly (string Name, string Sha256) dsig = ("dsig.xsd", "35cf8197da812c85e40d57891b35c94187569ed474a2dac813ce5090dafcd35c");
    public static readonly (string Name, string Sha256) FPA3 = ("FPA3.xsd", "152944f6eef9f5d69ef6e955ee173b32142b00a8c1c5222fc97dfab5910e8a8c");
    public static readonly (string Name, string Sha256) FPA4 = ("FPA4.xsd", "0b238434b0ad24c4cfc543afd6d1adcabc5978cdeab0b4235b0bc72f748e7b31");
    public static readonly (string Name, string Sha256) FPR3 = ("FPR3.xsd", "152944f6eef9f5d69ef6e955ee173b32142b00a8c1c5222fc97dfab5910e8a8c");
    public static readonly (string Name, string Sha256) FPR4 = ("FPR4.xsd", "0b238434b0ad24c4cfc543afd6d1adcabc5978cdeab0b4235b0bc72f748e7b31");
}
