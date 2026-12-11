// Checks the documented French transition period for the Factur-X BASIC-WL profile.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks profile use against an explicitly supplied processing date.</summary>
public static class FrenchInvoice15ProfilePeriod
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml, DateOnly? processingDate)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XElement[] profiles;
            if (root.Name == cii + "CrossIndustryInvoice")
                profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter")
                    .Elements(ram + "ID").Take(2).ToArray();
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || string.IsNullOrWhiteSpace(profiles[0].Value)) return Incomplete();
            if (profiles[0].Value != "urn:factur-x.eu:1p0:basicwl") return new(true, []);
            if (processingDate is null) return Incomplete();
            // The supplied standard says "until 1 September 2027". Treat that day
            // as ambiguous rather than guessing whether the endpoint is inclusive.
            var transition = new DateOnly(2027, 9, 1);
            if (processingDate == transition) return Incomplete();
            return processingDate.Value < transition ? new(true, []) : new(true,
                [new Issue("france-invoice-1.5", "error", "Factur-X BASIC-WL is outside its French transition period on the supplied processing date.", "AFNOR-BASICWL-PERIOD")]);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "The French profile transition period could not be established unambiguously.")]);
}
