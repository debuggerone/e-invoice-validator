using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks published 1.4 billing framework presence and final-invoice type compatibility.</summary>
public static class FrenchInvoice14ProcessPresence
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isUbl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") || root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isUbl) return Incomplete();
            XElement[] profiles, processes;
            if (isCii)
            {
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                if (contexts.Length != 1) return Incomplete();
                var guidelines = contexts.Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                var containers = contexts.Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Take(2).ToArray();
                if (guidelines.Length > 1 || containers.Length > 1) return Incomplete();
                profiles = guidelines.Elements(ram + "ID").Take(2).ToArray();
                processes = containers.Elements(ram + "ID").Take(2).ToArray();
            }
            else
            {
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                processes = root.Elements(cbc + "ProfileID").Take(2).ToArray();
            }
            if (profiles.Length != 1 || profiles[0].HasElements || processes.Length > 1 || processes.Any(p => p.HasElements)) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not ("urn:cen.eu:en16931:2017" or "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr") &&
                !(isCii && profile is ("urn:factur-x.eu:1p0:basicwl" or "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic" or "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"))) return Incomplete();
            if (processes.Length == 0 || string.IsNullOrWhiteSpace(processes[0].Value))
                return new(true, [new Issue("france-invoice-1.4", "error", "A French billing framework code is required.", "BR-FR-08")]);
            if (processes[0].Value is not ("B4" or "S4" or "M4")) return new(true, []);
            var types = isCii ? root.Elements(cii + "ExchangedDocument").Elements(ram + "TypeCode").Take(2).ToArray() :
                root.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode")).Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || string.IsNullOrWhiteSpace(types[0].Value)) return Incomplete();
            if (types[0].Value is "386" or "500" or "503")
                return new(true, [new Issue("france-invoice-1.4", "error", "A final invoice framework cannot use an advance invoice type.", "BR-FR-CO-08")]);
            return new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "The billing framework could not be assessed unambiguously.")]);
}
