// Binds correction output document types to the source process and invoice identity.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchCorrectionFlowType15
{
    internal static void Verify(byte[] source, string sourceType, FrenchReportingView15 view)
    {
        var root = FrenchBoundedXml.Load(source);
        XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var isCii = root.Name == cii + "CrossIndustryInvoice";
        var processFields = isCii
            ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray()
            : root.Elements(cbc + "ProfileID").Take(2).ToArray();
        if (processFields.Length > 1 || processFields.Any(field => field.HasElements))
            throw new InvalidDataException("The source billing process is ambiguous.");
        var process = processFields.SingleOrDefault()?.Value;
        if (process is not ("S9" or "B9" or "M9"))
        {
            if (view.InvoiceType != sourceType) throw new InvalidDataException("The correction view type conflicts with the source document.");
            return;
        }
        var ids = isCii ? root.Elements(cii + "ExchangedDocument").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ID").Take(2).ToArray();
        if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value))
            throw new InvalidDataException("The bidirectional source invoice identity is ambiguous.");
        var expected = view.InvoiceId == ids[0].Value ? sourceType : FrenchReporting15Mapping.MapBidirectionalInverseType(sourceType);
        if (view.InvoiceType != expected) throw new InvalidDataException("The correction view type conflicts with the bidirectional source group.");
    }
}
