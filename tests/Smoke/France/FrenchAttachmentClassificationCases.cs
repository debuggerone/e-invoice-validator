// Standalone cases for the French supporting-document classifier; call Run from the integrated smoke suite.

using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchAttachmentClassificationCases
{
    internal static void Run(Action<bool, string> check, French15CompositeValidator composite)
    {
        (string Code, FrenchAttachmentPurpose Purpose)[] codes =
        [
            ("RIB", FrenchAttachmentPurpose.BankAccountDetails),
            ("LISIBLE", FrenchAttachmentPurpose.ReadableInvoice),
            ("FEUILLE_DE_STYLE", FrenchAttachmentPurpose.Stylesheet),
            ("PJA", FrenchAttachmentPurpose.AdditionalAttachment),
            ("BORDEREAU_SUIVI", FrenchAttachmentPurpose.TrackingSlip),
            ("DOCUMENT_ANNEXE", FrenchAttachmentPurpose.AnnexDocument),
            ("BON_LIVRAISON", FrenchAttachmentPurpose.DeliveryNote),
            ("BON_COMMANDE", FrenchAttachmentPurpose.PurchaseOrder),
            ("BORDEREAU_SUIVI_VALIDATION", FrenchAttachmentPurpose.TrackingAndApprovalSlip),
            ("ETAT_ACOMPTE", FrenchAttachmentPurpose.AdvancePaymentStatement),
            ("FACTURE_PAIEMENT_DIRECT", FrenchAttachmentPurpose.DirectPaymentInvoice),
            ("RECAPITULATIF_COTRAITANCE", FrenchAttachmentPurpose.JointContractingSummary)
        ];
        foreach (var (code, purpose) in codes)
        {
            foreach (var xml in new[] { Ubl(UblReference(code)), Ubl(UblReference(code), credit: true), Cii(CiiReference(code)) })
            {
                var result = Extract(xml);
                check(result.Complete && result.Documents.Count == 1 && result.Documents[0].Description == code &&
                    result.Documents[0].Purpose == purpose && result.Documents[0].DocumentId == "doc-1" &&
                    result.Documents[0].ExternalUri == "https://example.test/a" && result.Documents[0].HasEmbeddedDocument &&
                    result.Documents[0].MimeCode == "application/pdf" && result.Documents[0].FileName == "a.pdf",
                    $"French supporting-document mapping: {code}");
            }
        }
        foreach (var description in new string?[] { null, "OTHER_PURPOSE", "lisible", " LISIBLE " })
        {
            foreach (var xml in new[] { Ubl(UblReference(description)), Cii(CiiReference(description)) })
            {
                var result = Extract(xml);
                check(result.Complete && result.Documents.Count == 1 && result.Documents[0].Description == description &&
                    result.Documents[0].Purpose == FrenchAttachmentPurpose.Unclassified,
                    "Unknown or absent supporting-document purpose is retained without rejection");
            }
        }
        var ubl = Ubl(UblReference("RIB") + "<cac:AdditionalDocumentReference><cbc:ID>object</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:AdditionalDocumentReference>" + UblReference("PJA"));
        var cii = Cii(CiiReference("RIB") + "<ram:AdditionalReferencedDocument><ram:IssuerAssignedID>object</ram:IssuerAssignedID><ram:TypeCode>130</ram:TypeCode></ram:AdditionalReferencedDocument>" + CiiReference("PJA"));
        var combined = composite.CheckInvoice(Encoding.UTF8.GetBytes(ubl), false, null);
        check(combined.AttachmentClassification is { Complete: true } classified && classified.Documents.Count == 2 &&
            classified.Documents[0].Purpose == FrenchAttachmentPurpose.BankAccountDetails,
            "French invoice composite returns classified supporting references");
        foreach (var xml in new[] { ubl, cii })
        {
            var result = Extract(xml);
            check(result.Complete && result.Documents.Count == 2 && result.Documents[0].Purpose == FrenchAttachmentPurpose.BankAccountDetails &&
                result.Documents[1].Purpose == FrenchAttachmentPurpose.AdditionalAttachment, "Only supporting references are returned in order");
        }
        check(Extract(Ubl("")).Complete && Extract(Cii("")).Complete, "An invoice may have no supporting documents");
        foreach (var xml in new[]
        {
            Ubl(UblReference("RIB").Replace("<cbc:ID>doc-1</cbc:ID>", "<cbc:ID>doc-1</cbc:ID><cbc:DocumentTypeCode> 916 </cbc:DocumentTypeCode>")),
            Cii(CiiReference("RIB").Replace("<ram:TypeCode>916</ram:TypeCode>", "<ram:TypeCode> 916 </ram:TypeCode>"))
        })
        {
            var normalized = Extract(xml);
            check(normalized.Complete && normalized.Documents.Count == 1 && normalized.Documents[0].Purpose == FrenchAttachmentPurpose.BankAccountDetails,
                "Document type code whitespace is normalized");
        }
        var noContent = Extract(Ubl("<cac:AdditionalDocumentReference><cbc:ID>external</cbc:ID></cac:AdditionalDocumentReference>"));
        check(noContent.Complete && noContent.Documents.Count == 1 && !noContent.Documents[0].HasEmbeddedDocument &&
            noContent.Documents[0].ExternalUri is null, "A reference need not include embedded content or a URI");
        foreach (var xml in new[]
        {
            Ubl(UblReference("RIB").Replace("<cbc:DocumentDescription>RIB</cbc:DocumentDescription>", "<cbc:DocumentDescription>RIB</cbc:DocumentDescription><cbc:DocumentDescription>PJA</cbc:DocumentDescription>")),
            Cii(CiiReference("RIB").Replace("<ram:Name>RIB</ram:Name>", "<ram:Name>RIB</ram:Name><ram:Name>PJA</ram:Name>")),
            Ubl(UblReference("RIB").Replace("<cbc:ID>doc-1</cbc:ID>", "<cbc:ID>doc-1</cbc:ID><cbc:ID>doc-2</cbc:ID>")),
            Cii(CiiReference("RIB").Replace("<ram:TypeCode>916</ram:TypeCode>", "")),
            Cii(CiiReference("RIB").Replace("<ram:TypeCode>916</ram:TypeCode>", "<ram:TypeCode>916</ram:TypeCode><ram:TypeCode>130</ram:TypeCode>")),
            Ubl(UblReference("RIB").Replace("<cbc:ID>doc-1</cbc:ID>", "")),
            Ubl(UblReference("RIB").Replace("<cbc:DocumentDescription>RIB</cbc:DocumentDescription>", "<cbc:DocumentDescription><x>RIB</x></cbc:DocumentDescription>")),
            Ubl(UblReference("RIB").Replace("</cac:Attachment>", "</cac:Attachment><cac:Attachment/>")),
            Ubl(UblReference("RIB").Replace("<cbc:URI>https://example.test/a</cbc:URI>", "<cbc:URI>https://example.test/a</cbc:URI><cbc:URI>https://example.test/b</cbc:URI>")),
            Ubl(UblReference("RIB").Replace("<cbc:ID>doc-1</cbc:ID>", "<cbc:ID>doc-1</cbc:ID><cbc:DocumentTypeCode>unknown</cbc:DocumentTypeCode>")),
            Cii(CiiReference("RIB")).Replace("<ram:ApplicableHeaderTradeAgreement>", "<ram:ApplicableHeaderTradeAgreement/><ram:ApplicableHeaderTradeAgreement>"),
            Cii(CiiReference("RIB")).Replace("</rsm:CrossIndustryInvoice>", "<rsm:SupplyChainTradeTransaction/></rsm:CrossIndustryInvoice>"),
            Ubl(UblReference("RIB")).Replace("</Invoice>", ""),
            "<!DOCTYPE Invoice [<!ENTITY e 'RIB'>]>" + Ubl(UblReference("RIB")),
            "<Invoice/>"
        })
        {
            var result = Extract(xml);
            check(!result.Complete && result.Documents.Count == 0, "Malformed or ambiguous XML yields no partial classification");
        }
        var partial = Extract(Ubl(UblReference("RIB") + UblReference("PJA").Replace("<cbc:ID>doc-1</cbc:ID>", "")));
        check(!partial.Complete && partial.Documents.Count == 0, "A later ambiguous reference cannot produce partial results");
    }

    private static FrenchAttachmentClassificationResult Extract(string xml) => FrenchAttachmentClassification.Extract(Encoding.UTF8.GetBytes(xml));

    private static string UblReference(string? description) =>
        "<cac:AdditionalDocumentReference><cbc:ID>doc-1</cbc:ID>" +
        (description is null ? "" : $"<cbc:DocumentDescription>{description}</cbc:DocumentDescription>") +
        "<cac:Attachment><cbc:EmbeddedDocumentBinaryObject mimeCode=\"application/pdf\" filename=\"a.pdf\">AQ==</cbc:EmbeddedDocumentBinaryObject>" +
        "<cac:ExternalReference><cbc:URI>https://example.test/a</cbc:URI></cac:ExternalReference></cac:Attachment></cac:AdditionalDocumentReference>";

    private static string CiiReference(string? description) =>
        "<ram:AdditionalReferencedDocument><ram:IssuerAssignedID>doc-1</ram:IssuerAssignedID><ram:URIID>https://example.test/a</ram:URIID><ram:TypeCode>916</ram:TypeCode>" +
        (description is null ? "" : $"<ram:Name>{description}</ram:Name>") +
        "<ram:AttachmentBinaryObject mimeCode=\"application/pdf\" filename=\"a.pdf\">AQ==</ram:AttachmentBinaryObject></ram:AdditionalReferencedDocument>";

    private static string Ubl(string references, bool credit = false)
    {
        var name = credit ? "CreditNote" : "Invoice";
        return $"<{name} xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:{name}-2\" xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\">{references}</{name}>";
    }

    private static string Cii(string references) =>
        "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\"><rsm:SupplyChainTradeTransaction><ram:ApplicableHeaderTradeAgreement>" +
        references + "</ram:ApplicableHeaderTradeAgreement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>";
}
