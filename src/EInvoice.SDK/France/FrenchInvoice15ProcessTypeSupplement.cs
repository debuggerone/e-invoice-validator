// Checks the French billing-process and invoice-type combination.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks whether a final invoice process is combined with an advance invoice type.</summary>
public static class FrenchInvoice15ProcessTypeSupplement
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
            IEnumerable<XElement> processes, types;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                processes = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID");
                types = root.Elements(cii + "ExchangedDocument").Elements(ram + "TypeCode");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"))
            {
                processes = root.Elements(cbc + "ProfileID");
                types = root.Elements(cbc + "InvoiceTypeCode");
            }
            else if (root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                processes = root.Elements(cbc + "ProfileID");
                types = root.Elements(cbc + "CreditNoteTypeCode");
            }
            else return Incomplete();
            var p = processes.Take(2).ToArray();
            var t = types.Take(2).ToArray();
            if (p.Length != 1 || t.Length != 1 || p[0].HasElements || t[0].HasElements ||
                string.IsNullOrWhiteSpace(p[0].Value) || string.IsNullOrWhiteSpace(t[0].Value)) return Incomplete();
            return p[0].Value is "B4" or "S4" or "M4" && t[0].Value is "386" or "500" or "503"
                ? new(true, [new Issue("france-invoice-1.5", "error", "A final invoice process cannot use an advance invoice type.", "BR-FR-CO-08")])
                : new(true, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Billing process and invoice type could not be established unambiguously.")]);
}
