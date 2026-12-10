using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static HashSet<XElement> RecordRepeatedSingletons(XElement element, List<string> losses, string path, IReadOnlyCollection<XName> repeatable, List<InvoiceExtension>? extensions = null)
    {
        var captured = new HashSet<XElement>();
        foreach (var group in element.Elements().GroupBy(x => x.Name))
            if (group.Count() > 1 && !repeatable.Contains(group.Key))
            {
                var children = group.ToArray();
                for (var index = 1; index < children.Length; index++)
                {
                    var extraPath = path + "/" + LossPathName(group.Key) + "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
                    if (extensions is null)
                    {
                        losses.Add(extraPath + " (additional occurrence)");
                        CollectUnsupportedSubtree(children[index], losses, extraPath);
                    }
                    else
                    {
                        CaptureCiiExtension(extensions, children[index], extraPath);
                        captured.Add(children[index]);
                    }
                }
            }
        return captured;
    }

    private static void CollectUnsupportedSubtree(XElement element, List<string> losses, string path)
    {
        losses.Add(path);
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
            losses.Add(path + "/@" + LossPathName(attribute.Name));
        foreach (var group in element.Elements().GroupBy(x => x.Name))
        {
            var children = group.ToArray();
            for (var i = 0; i < children.Length; i++)
                CollectUnsupportedSubtree(children[i], losses, path + "/" + LossPathName(children[i].Name) +
                    (children.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : ""));
        }
    }

    internal static string LossPathName(XName name) => name.Namespace == XNamespace.None || name.Namespace == Cbc || name.Namespace == Cac ||
        name.Namespace == InvoiceNs || name.Namespace == CreditNoteNs || name.Namespace == Rsm || name.Namespace == Ram || name.Namespace == Udt || name.Namespace == Qdt
        ? name.LocalName : "{" + name.NamespaceName + "}" + name.LocalName;

    private static void RecordTrimmedTextLoss(XElement element, List<string> losses, string path)
    {
        if (element.HasElements || element.Value.Length == element.Value.Trim().Length)
            return;
        if (element.Name == Cbc + "Note" && (element.Parent?.Name == InvoiceNs + "Invoice" || element.Parent?.Name == CreditNoteNs + "CreditNote"))
            return;
        if (element.Name == Cbc + "Name" && element.Parent?.Name == Cac + "AdditionalItemProperty")
            return;
        if (element.Name == Ram + "Content" && element.Parent?.Parent?.Name == Rsm + "ExchangedDocument")
            return;
        if (element.Name == Ram + "Name" && element.Parent?.Name == Ram + "AdditionalReferencedDocument")
            return;
        if (element.Name == Ram + "Description" && element.Parent?.Name == Ram + "ApplicableProductCharacteristic")
            return;
        if ((element.Name.Namespace == Cbc || element.Name.Namespace == Ram) && element.Name.LocalName is
            "ID" or "LineID" or "IssuerAssignedID" or "GlobalID" or "URIID" or "EndpointID" or "CompanyID" or "Name" or "RegistrationName" or
            "TradingBusinessName" or "Description" or "Note" or "Content" or "PersonName" or "ElectronicMail" or "CompleteNumber" or "Telephone" or
            "StreetName" or "AdditionalStreetName" or "Line" or "LineOne" or "LineTwo" or "LineThree" or "CityName" or "PostalZone" or "PostcodeCode" or
            "CountrySubentity" or "CountrySubDivisionName" or "CompanyLegalForm" or "PaymentID" or "PaymentReference" or "AccountName" or
            "IBANID" or "ProprietaryID" or "BICID" or "HolderName" or "CardholderName" or "DirectDebitMandateID" or "BuyerReference" or
            "AccountingCost" or "SalesOrderID" or "BuyerAssignedID" or "SellerAssignedID" or "Reason" or "AllowanceChargeReason" or "ExemptionReason" or "TaxExemptionReason")
            losses.Add(path + " (leading or trailing whitespace would be removed)");
    }

    private static string SourcePath(XElement element)
    {
        var segments = element.AncestorsAndSelf().Reverse().Select(node =>
        {
            var siblings = node.Parent?.Elements(node.Name).ToArray();
            var index = siblings is { Length: > 1 } ? "[" + (Array.IndexOf(siblings, node) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "";
            return LossPathName(node.Name) + index;
        });
        return "/" + string.Join("/", segments);
    }

}
