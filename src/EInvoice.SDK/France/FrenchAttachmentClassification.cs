// Extracts French supporting-document purposes without treating the examples as a closed list.

using System.Xml;
using System.Xml.Linq;

namespace EInvoice.SDK.France;

/// <summary>A recognised BR-FR-17 supporting-document purpose.</summary>
public enum FrenchAttachmentPurpose
{
    Unclassified,
    BankAccountDetails,
    ReadableInvoice,
    Stylesheet,
    AdditionalAttachment,
    TrackingSlip,
    AnnexDocument,
    DeliveryNote,
    PurchaseOrder,
    TrackingAndApprovalSlip,
    AdvancePaymentStatement,
    DirectPaymentInvoice,
    JointContractingSummary
}

/// <summary>A supporting-document reference and the classification of its description.</summary>
/// <remarks>The description is preserved as supplied, including unknown values. Embedded content is not decoded or returned.</remarks>
public sealed record FrenchAttachmentReference(
    string DocumentId,
    string? Description,
    FrenchAttachmentPurpose Purpose,
    string? ExternalUri,
    bool HasEmbeddedDocument,
    string? MimeCode,
    string? FileName);

/// <summary>Whether extraction was unambiguous and, if so, the mapped supporting documents in document order.</summary>
/// <remarks>Complete means extraction completed; it does not imply schema or invoice validity.</remarks>
public sealed record FrenchAttachmentClassificationResult(bool Complete, IReadOnlyList<FrenchAttachmentReference> Documents);

/// <summary>Extracts and classifies the BR-FR-17 supporting-document descriptions in CII and UBL.</summary>
public static class FrenchAttachmentClassification
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>Classifies an exact description value; other values are preserved as unclassified.</summary>
    public static FrenchAttachmentPurpose Classify(string? description) => description switch
    {
        "RIB" => FrenchAttachmentPurpose.BankAccountDetails,
        "LISIBLE" => FrenchAttachmentPurpose.ReadableInvoice,
        "FEUILLE_DE_STYLE" => FrenchAttachmentPurpose.Stylesheet,
        "PJA" => FrenchAttachmentPurpose.AdditionalAttachment,
        "BORDEREAU_SUIVI" => FrenchAttachmentPurpose.TrackingSlip,
        "DOCUMENT_ANNEXE" => FrenchAttachmentPurpose.AnnexDocument,
        "BON_LIVRAISON" => FrenchAttachmentPurpose.DeliveryNote,
        "BON_COMMANDE" => FrenchAttachmentPurpose.PurchaseOrder,
        "BORDEREAU_SUIVI_VALIDATION" => FrenchAttachmentPurpose.TrackingAndApprovalSlip,
        "ETAT_ACOMPTE" => FrenchAttachmentPurpose.AdvancePaymentStatement,
        "FACTURE_PAIEMENT_DIRECT" => FrenchAttachmentPurpose.DirectPaymentInvoice,
        "RECAPITULATIF_COTRAITANCE" => FrenchAttachmentPurpose.JointContractingSummary,
        _ => FrenchAttachmentPurpose.Unclassified
    };

    /// <summary>Extracts header supporting-document references. No partial results are returned for ambiguous XML.</summary>
    public static FrenchAttachmentClassificationResult Extract(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            IEnumerable<XElement> documents;
            bool cii;
            if (root.Name == Cii + "CrossIndustryInvoice")
            {
                cii = true;
                var transaction = Single(root, Cii + "SupplyChainTradeTransaction", required: true)!;
                var agreement = Single(transaction, Ram + "ApplicableHeaderTradeAgreement", required: true)!;
                documents = agreement.Elements(Ram + "AdditionalReferencedDocument");
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                cii = false;
                documents = root.Elements(Cac + "AdditionalDocumentReference");
            }
            else throw new InvalidDataException("Unsupported invoice root.");

            var references = new List<FrenchAttachmentReference>();
            var examined = 0;
            foreach (var document in documents)
            {
                if (++examined > 10000) throw new InvalidDataException("Too many supporting-document references.");
                var type = Value(document, cii ? Ram + "TypeCode" : Cbc + "DocumentTypeCode")?.Trim();
                if (cii && string.IsNullOrWhiteSpace(type)) throw new InvalidDataException("Missing CII document type.");
                if (cii ? type != "916" : type is "130" or "50") continue;
                if (!cii && type is not null and not "916") throw new InvalidDataException("Ambiguous UBL document type.");

                var id = Value(document, cii ? Ram + "IssuerAssignedID" : Cbc + "ID");
                if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing supporting document identifier.");
                var description = Value(document, cii ? Ram + "Name" : Cbc + "DocumentDescription");
                XElement? binary;
                string? uri;
                if (cii)
                {
                    uri = Value(document, Ram + "URIID");
                    binary = Single(document, Ram + "AttachmentBinaryObject");
                }
                else
                {
                    var attachment = Single(document, Cac + "Attachment");
                    var external = attachment is null ? null : Single(attachment, Cac + "ExternalReference");
                    uri = external is null ? null : Value(external, Cbc + "URI");
                    binary = attachment is null ? null : Single(attachment, Cbc + "EmbeddedDocumentBinaryObject");
                }
                if (binary?.HasElements == true) throw new InvalidDataException("Invalid embedded document.");
                references.Add(new(id, description, Classify(description), uri, binary is not null,
                    (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename")));
            }
            return new(true, references.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, Array.Empty<FrenchAttachmentReference>());
        }
    }

    private static XElement? Single(XElement parent, XName name, bool required = false)
    {
        var elements = parent.Elements(name).Take(2).ToArray();
        if (elements.Length > 1 || (required && elements.Length != 1))
            throw new InvalidDataException("Ambiguous mapped element.");
        return elements.SingleOrDefault();
    }

    private static string? Value(XElement parent, XName name)
    {
        var element = Single(parent, name);
        if (element?.HasElements == true) throw new InvalidDataException("Invalid mapped value.");
        return element?.Value;
    }
}
